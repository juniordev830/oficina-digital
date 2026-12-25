"""Generate a private, deterministic source ZIP with an explicit allowlist."""
import argparse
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
        contents.append((name, path.read_bytes()))

    output.parent.mkdir(parents=True, exist_ok=True)
    # Exclusive creation avoids replacing a previously generated archive.
    with ZipFile(output, mode="x", compression=ZIP_STORED) as archive:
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
