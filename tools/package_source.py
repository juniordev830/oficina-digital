"""Generate a private, deterministic source ZIP with an explicit allowlist."""
import argparse
import os
import stat
from pathlib import Path
from zipfile import ZIP_STORED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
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


def build(output: Path) -> None:
    contents = []
    for name in sorted(FILES):
        path = ROOT / name
        if not path.is_file() or path.resolve() != path:
            raise ValueError(f"expected a regular source file: {name}")
        # Rejeita também links físicos e verifica o descritor efetivamente
        # aberto; o checkout e seus diretórios devem estar sob controle local.
        flags = os.O_RDONLY | getattr(os, "O_BINARY", 0)
        flags |= getattr(os, "O_NOFOLLOW", 0) | getattr(os, "O_NONBLOCK", 0)
        with os.fdopen(os.open(path, flags), "rb") as source:
            info = os.fstat(source.fileno())
            if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1:
                raise ValueError(f"expected a regular source file with one link: {name}")
            contents.append((name, source.read()))

    output.parent.mkdir(parents=True, exist_ok=True)
    # Exclusive creation also requests private permissions from the first
    # open on POSIX, not a chmod after writing potentially readable bytes.
    flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_BINARY", 0)
    with os.fdopen(os.open(output, flags, 0o600), "wb") as target:
        with ZipFile(target, mode="w", compression=ZIP_STORED) as archive:
            for name, data in contents:
                entry = ZipInfo(name, (1980, 1, 1, 0, 0, 0))
                entry.create_system = 3
                entry.external_attr = 0o100644 << 16
                archive.writestr(entry, data)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    build(args.output)
