"""Verify identical archives and run the test consumer from a clean extraction."""
from csv import reader
from hashlib import sha256
import os
import stat
from pathlib import Path
from subprocess import check_output, run
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from unittest.mock import patch

from package_source import FILES, build


def verify_changed_source(root: Path) -> None:
    """Refuse to archive mixed file revisions; use only synthetic fixtures."""
    root.mkdir()
    first, second = root / "a.txt", root / "b.txt"
    first.write_bytes(b"revision-a")
    second.write_bytes(b"revision-b")
    before = first.stat()
    original_open = os.open

    def open_while_changing(path, flags, *args, **kwargs):
        if path == second:
            first.write_bytes(b"revision-c")  # same length
            os.utime(first, ns=(before.st_atime_ns, before.st_mtime_ns + 2_000_000_000))
        return original_open(path, flags, *args, **kwargs)

    output = root / "mixed.zip"
    with patch("package_source.ROOT", root), patch("package_source.FILES", ("a.txt", "b.txt")), \
            patch("package_source.os.open", side_effect=open_while_changing):
        try:
            build(output)
        except ValueError:
            pass
        else:
            raise RuntimeError("source modified during collection was accepted")
    if output.exists() or first.read_bytes() != b"revision-c":
        raise RuntimeError("refusal modified source or created an output")


def verify_source_bounds(root: Path) -> None:
    root.mkdir()
    member = root / "README.md"
    limit = 2 * 1024 * 1024
    member.write_bytes(b"x" * limit)
    with patch("package_source.ROOT", root), patch("package_source.FILES", ("README.md",)):
        output = root / "limit.zip"
        build(output)
        with ZipFile(output) as archive:
            if len(archive.read("README.md")) != limit:
                raise RuntimeError("boundary source not preserved")
        member.write_bytes(b"x" * (limit + 1))
        blocked = root / "oversized.zip"
        try:
            build(blocked)
        except ValueError:
            pass
        else:
            raise RuntimeError("oversized source accepted")
        if blocked.exists() or member.stat().st_size != limit + 1:
            raise RuntimeError("refusal modified source or created an output")


def verify_growing_source(root: Path) -> None:
    root.mkdir()
    member = root / "README.md"
    member.write_bytes(b"original")
    original_fstat = os.fstat
    changed = False

    def fstat_while_changing(fd):
        nonlocal changed
        info = original_fstat(fd)
        if not changed:
            changed = True
            with member.open("ab") as source:
                source.write(b"-external-change")
        return info

    output = root / "growing.zip"
    with patch("package_source.ROOT", root), patch("package_source.FILES", ("README.md",)), \
            patch("package_source.os.fstat", side_effect=fstat_while_changing):
        try:
            build(output)
        except ValueError:
            pass
        else:
            raise RuntimeError("source changed between inspection and read was accepted")
    if output.exists() or member.read_bytes() != b"original-external-change":
        raise RuntimeError("refusal modified source or created an output")


def main() -> None:
    with TemporaryDirectory() as directory:
        root = Path(directory).resolve()
        verify_changed_source(root / "changing")
        verify_source_bounds(root / "bounds")
        verify_growing_source(root / "growing")
        print("Source guards: collection changes, read changes and size limit verified")
        first, second = root / "first.zip", root / "second.zip"
        # Make the permission regression independent of the caller's umask.
        previous_umask = os.umask(0o022) if os.name == "posix" else None
        try:
            build(first)
            build(second)
        finally:
            if previous_umask is not None:
                os.umask(previous_umask)
        content = first.read_bytes()
        if os.name == "posix":
            for package in (first, second):
                if stat.S_IMODE(package.stat().st_mode) & 0o077:
                    raise RuntimeError("source package accessible to other users")
        try:
            build(first)
        except FileExistsError:
            pass
        else:
            raise RuntimeError("source package overwritten")
        if first.read_bytes() != content:
            raise RuntimeError("existing source package changed")
        if content != second.read_bytes():
            raise RuntimeError("source packages differ")
        with ZipFile(first) as archive:
            if archive.testzip() is not None or archive.namelist() != sorted(FILES):
                raise RuntimeError("invalid source package")
            extracted = root / "source"
            archive.extractall(extracted)
        if os.name == "posix":
            alias = root / "alias.zip"
            alias.symlink_to(first)
            try:
                build(alias)
            except FileExistsError:
                pass
            else:
                raise RuntimeError("symbolic output overwritten")
            if not alias.is_symlink() or first.read_bytes() != content:
                raise RuntimeError("existing package changed via symbolic output")
            # Isolated synthetic checkout: never link to a real personal file.
            fake = root / "fake"
            fake.mkdir()
            original = fake / "original"
            original.write_text("synthetic fixture", encoding="utf-8")
            linked = fake / "README.md"
            os.link(original, linked)
            blocked = root / "blocked.zip"
            with patch("package_source.ROOT", fake), patch("package_source.FILES", ("README.md",)):
                try:
                    build(blocked)
                except ValueError:
                    pass
                else:
                    raise RuntimeError("hard-linked source accepted")
            if blocked.exists() or original.read_text(encoding="utf-8") != "synthetic fixture":
                raise RuntimeError("source or output modified after hard-link rejection")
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
