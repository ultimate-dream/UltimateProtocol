# /// script
# requires-python = ">=3.11"
# dependencies = ["click>=8.1,<9"]
# ///
"""Generate GUO geometry locally using the player's own client files."""

import hashlib
import os
import shutil
import subprocess
import tempfile
from pathlib import Path

import click

ROOT = Path(__file__).resolve().parents[1]
DIRECTORY = click.Path(file_okay=False, path_type=Path, resolve_path=True)


def check_geometry_stamp():
    shared = ROOT / "shared"
    stamp = shared / "enclosures/GeometryBuild.cs"
    sources = sorted((shared / "enclosures").glob("*.cs")) + sorted(
        (shared / "shapes").glob("*.cs")
    )
    digest = hashlib.sha256()
    for source in sources:
        if source != stamp:
            digest.update(source.read_bytes())
    if f'"{digest.hexdigest().upper()}"' not in stamp.read_text(encoding="utf-8"):
        raise click.ClickException(
            "Stale geometry source hash. Check the protocol revision and LF line endings."
        )


@click.command()
@click.option(
    "--assets",
    type=DIRECTORY,
    required=True,
    help="Your local UO installation with art, tiledata and maps.",
)
@click.option(
    "--output",
    type=DIRECTORY,
    default=ROOT / "generated",
    show_default=True,
    help="New output directory.",
)
@click.option(
    "--classicuo",
    type=DIRECTORY,
    default=ROOT.parent / "ClassicUO",
    show_default=True,
    help="ClassicUO source checkout with submodules.",
)
@click.option(
    "--servuo",
    type=DIRECTORY,
    default=ROOT.parent / "ServUO",
    show_default=True,
    help="ServUO pub57 source for offline door placement.",
)
@click.option(
    "--map",
    "maps",
    type=click.IntRange(0, 5),
    multiple=True,
    help="Also generate this facet's room archive. Repeat for multiple maps.",
)
@click.option(
    "--all-maps", is_flag=True, help="Generate room archives for maps 0 through 5."
)
def generate(assets, output, classicuo, servuo, maps, all_maps):
    """Build shapes and optionally room archives. Keep generated data local."""
    if all_maps and maps:
        raise click.UsageError("Choose --map or --all-maps.")
    if all_maps:
        maps = range(6)
    if output.exists() or output.is_relative_to(assets):
        raise click.UsageError(
            "Choose a new output directory outside the game installation."
        )
    if not shutil.which("dotnet"):
        raise click.ClickException("Install the .NET 10 SDK.")
    required = [
        assets / "tiledata.mul",
        classicuo / "src/ClassicUO.Assets/ClassicUO.Assets.csproj",
    ]
    if maps:
        required.append(servuo / "Scripts/Items/Functional/Doors.cs")
        check_geometry_stamp()
    for path in required:
        if not path.is_file():
            raise click.ClickException(f"Missing input {path}")
    if not any((assets / name).is_file() for name in ("artLegacyMUL.uop", "art.mul")):
        raise click.ClickException("No game art found in --assets.")

    def run(project, *args):
        try:
            subprocess.run(
                [
                    "dotnet",
                    "run",
                    "-c",
                    "Release",
                    "--project",
                    ROOT / "scripts" / project,
                    "--",
                    *args,
                ],
                env=dict(os.environ, ClassicUORoot=str(classicuo)),
                check=True,
            )
        except subprocess.CalledProcessError as exc:
            raise click.ClickException(
                f"{project} failed with exit code {exc.returncode}."
            ) from exc

    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as temp:
        stage = Path(temp) / "client"
        shapes = stage / "shapes"
        shapes.mkdir(parents=True)
        shutil.copyfile(
            ROOT / "shared/shapes/shapes.overrides.jsonl",
            shapes / "shapes.overrides.jsonl",
        )
        run("shapes", assets, shapes / "shapes.jsonl")
        for facet in dict.fromkeys(maps):
            server = Path(temp) / "server"
            run("enclosures", assets, shapes, servuo, server, "--map", str(facet))
            dest = stage / "enclosures" / str(facet)
            dest.mkdir(parents=True)
            (server / str(facet) / "topology.uoma").rename(dest / "topology.uoma")
        stage.rename(output)
    click.echo(f"Generated local geometry in {output}")


if __name__ == "__main__":
    generate()
