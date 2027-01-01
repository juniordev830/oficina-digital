"""Generate a private, deterministic source ZIP with an explicit allowlist."""
import argparse
import os
import stat
from pathlib import Path
from tempfile import NamedTemporaryFile
from zipfile import ZIP_STORED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
MAX_SOURCE_BYTES = 2 * 1024 * 1024
FILES = (
    ".github/workflows/ci.yml",
    ".gitignore",
    "CHANGELOG.md",
    "README.md",
    "docs/ENGENHARIA_REVERSA.md",
    "docs/GUIA_DE_VALIDACAO.md",
    "docs/specs/corrigir-item-do-rascunho.md",
    "docs/specs/retirar-orcamento-enviado.md",
    "examples/Benchmark/Benchmark.csproj",
    "examples/Benchmark/Program.cs",
    "examples/PrimeiraOrdem/PrimeiraOrdem.csproj",
    "examples/PrimeiraOrdem/Program.cs",
    "src/OficinaDigital/Cadastro.cs",
    "src/OficinaDigital/Domain.cs",
    "src/OficinaDigital/Gestao.cs",
    "src/OficinaDigital/OficinaDigital.csproj",
    "src/OficinaDigital/Orcamentos.cs",
    "tests/OficinaDigital.Tests/OficinaDigital.Tests.csproj",
    "tests/OficinaDigital.Tests/Program.cs",
    "tools/package_source.py",
    "tools/verify_source.py",
)


def fingerprint(info: os.stat_result) -> tuple:
    """Identity and metadata used to detect observable concurrent edits."""
    return (
        info.st_dev, info.st_ino, info.st_mode, info.st_nlink,
        info.st_size, info.st_mtime_ns,
        # On Windows ctime represents creation time, not metadata changes.
        info.st_ctime_ns if os.name == "posix" else None,
    )


def source_stat(path: Path, name: str) -> os.stat_result:
    info = path.lstat()
    if path.resolve() != path or not stat.S_ISREG(info.st_mode) or info.st_nlink != 1:
        raise ValueError(f"expected a regular source file with one link: {name}")
    if info.st_size > MAX_SOURCE_BYTES:
        raise ValueError(f"source file exceeds {MAX_SOURCE_BYTES} bytes: {name}")
    return info


def build(output: Path) -> None:
    contents = []
    for name in sorted(FILES):
        path = ROOT / name
        info = source_stat(path, name)
        before = fingerprint(info)
        # Rejeita links e verifica o descritor efetivamente aberto. O checkout
        # e seus diretórios devem estar sob controle local.
        flags = os.O_RDONLY | getattr(os, "O_BINARY", 0)
        flags |= getattr(os, "O_NOFOLLOW", 0) | getattr(os, "O_NONBLOCK", 0)
        with os.fdopen(os.open(path, flags), "rb") as source:
            if fingerprint(os.fstat(source.fileno())) != before:
                raise ValueError(f"source changed before reading: {name}")
            data = source.read(MAX_SOURCE_BYTES + 1)
            if len(data) > MAX_SOURCE_BYTES:
                raise ValueError(f"source file exceeds {MAX_SOURCE_BYTES} bytes: {name}")
            if fingerprint(os.fstat(source.fileno())) != before or len(data) != info.st_size:
                raise ValueError(f"source changed during reading: {name}")
            contents.append((name, data, before))

    # A file collected early may have changed while later members were read.
    # Recheck the paths before opening the output; this is not a filesystem
    # transaction and does not replace a trusted, stable checkout.
    for name, _, before in contents:
        if fingerprint(source_stat(ROOT / name, name)) != before:
            raise ValueError(f"source changed during collection: {name}")

    output.parent.mkdir(parents=True, exist_ok=True)
    # Stage privately beside the destination. A complete validated ZIP is
    # published by an exclusive hard link; an existing destination wins.
    staged = None
    try:
        with NamedTemporaryFile(mode="w+b", prefix=".oficina-", suffix=".tmp",
                                dir=output.parent, delete=False) as target:
            staged = Path(target.name)
            with ZipFile(target, mode="w", compression=ZIP_STORED) as archive:
                for name, data, _ in contents:
                    entry = ZipInfo(name, (1980, 1, 1, 0, 0, 0))
                    entry.create_system = 3
                    entry.external_attr = 0o100644 << 16
                    archive.writestr(entry, data)
            target.flush()
            os.fsync(target.fileno())
        with ZipFile(staged) as archive:
            if archive.namelist() != sorted(FILES) or archive.testzip() is not None:
                raise ValueError("invalid staged archive")
        for name, _, before in contents:
            if fingerprint(source_stat(ROOT / name, name)) != before:
                raise ValueError(f"source changed during packaging: {name}")
        os.link(staged, output)
    finally:
        if staged is not None:
            staged.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    build(args.output)
