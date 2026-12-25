"""Verify identical archives and run the test consumer from a clean extraction."""
from csv import reader
from hashlib import sha256
from pathlib import Path
from subprocess import check_output, run
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from package_source import FILES, build


def main() -> None:
    with TemporaryDirectory() as directory:
        root = Path(directory)
        first, second = root / "first.zip", root / "second.zip"
        build(first)
        build(second)
        content = first.read_bytes()
        if content != second.read_bytes():
            raise RuntimeError("source packages differ")
        with ZipFile(first) as archive:
            if archive.testzip() is not None or archive.namelist() != sorted(FILES):
                raise RuntimeError("invalid source package")
            extracted = root / "source"
            archive.extractall(extracted)
        run(["dotnet", "run", "--project",
             "tests/OficinaDigital.Tests/OficinaDigital.Tests.csproj",
             "--configuration", "Release"], cwd=extracted, check=True)
        output = check_output(["dotnet", "run", "--project",
                               "examples/PrimeiraOrdem/PrimeiraOrdem.csproj",
                               "--configuration", "Release"],
                              cwd=extracted, text=True)
        records = list(reader(output.splitlines(), delimiter=";"))
        if (len(records) != 2
                or records[0] != ["id", "cliente", "equipamento", "status",
                                  "prioridade", "tecnico", "aberta_em", "prazo"]
                or len(records[1]) != 8
                or records[1][:4] != ["1", "Cliente Exemplo",
                                      "Marca Exemplo Modelo X", "Entregue"]):
            raise RuntimeError("unexpected consumer CSV")
        print(f"Source ZIP: {len(content)} bytes SHA-256 {sha256(content).hexdigest()}")


if __name__ == "__main__":
    main()
