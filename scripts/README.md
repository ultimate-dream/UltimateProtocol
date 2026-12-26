# Build the client's geometry locally

Use your own UO installation. Keep both the inputs and the generated files
local. The BSD license covers our code and does not grant rights to game data.
This command builds collision shapes and room cutaways separately from the
UltimateAssets model bake.

Install uv, Git and the .NET 10 SDK. From the UltimateProtocol root, prepare
the following sibling source trees once. You can reuse GUO's ClassicUO
checkout with `--classicuo /path/to/GUO/sources/ClassicUO`. ServUO is needed
only for rooms. These are the public revisions used for verification.

```sh
git clone --no-checkout https://github.com/ClassicUO/ClassicUO.git ../ClassicUO
git -C ../ClassicUO checkout --detach ee79d7ebc1cc0e53ff84fe6cae17d389e2737f93
git -C ../ClassicUO submodule update --init --recursive
git clone --no-checkout https://github.com/ServUO/ServUO.git ../ServUO
git -C ../ServUO -c core.autocrlf=false checkout --detach d76bf4443cf76d081ddaf8f57c87ff33749256af
```

Run one command with a fresh output path. Omit `--map` for shapes alone,
repeat it to select several facets or use `--all-maps` for maps 0–5.
A full map can take several minutes or longer. Use `--help` for path overrides.

```sh
uv run --script scripts/generate.py --assets "/path/to/Ultima Online" --map 5 --output generated
```

The output contains `shapes/shapes.jsonl`, `shapes/shapes.overrides.jsonl`
and one `enclosures/<map>/topology.uoma` per selected map. Use the locations
expected by your client loader. The tool does not change GUO or install
anything into the game. It verifies each archive against the local files
before publishing the directory. The server rebuild index stays out of it.

The loader uses the 7.0.117.33 format settings. Shape output uses UTF-8
without a BOM and LF line endings on all platforms. Game versions, maps,
decoration inputs and file bytes affect the result. Do not reuse another
installation's archive or convert the generated text to CRLF. For networked
rooms the server and client must agree on the geometry and content ID.
The offline door pass reads ServUO decoration configs and door definitions
as inputs. No server process, compiled ServUO assembly or server checkout
is required at game runtime.

## Checks

```sh
dotnet run -c Release --project scripts/shapes -- self-test
dotnet run -c Release --project scripts/shapes -- validate-data generated/shapes/shapes.jsonl
```

For a bounded development check, generate shapes first, then run the
following from this directory's parent. This low-level command also writes
server diagnostics. A bounded archive is unsuitable for normal gameplay.

```sh
dotnet run -c Release --project scripts/enclosures -- "/path/to/Ultima Online" generated/shapes ../ServUO generated/test --map 0 --bounds 1400 1600 64 64
```
