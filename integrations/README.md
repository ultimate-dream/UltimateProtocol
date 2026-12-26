# Reference UltimateProtocol from GUO

UltimateProtocol is the source of truth for shared files. Send shared fixes
here as pull requests, then update GUO's pinned revision after review. Keep
GUO-specific adapters in GUO. A temporary GUO fix should be sent upstream
before the next sync.

`GUO.targets` is an optional MSBuild example for the full GUO #214 tree at
`a17fdf92da7512211756a1d1fa789f5a36a373a3`. Its allowlist covers 72 byte-identical
C# files from that snapshot. For smaller PRs, take only the applicable entries
and their dependencies. Review the list on every version bump. The build
performs no downloads and adds no game data.

## Example with a pinned Git checkout

From GUO's repository root, prepare a separate sibling source checkout on
developer machines and in CI. Set `PROTOCOL_SHA` to the reviewed full commit
ID containing this example. Use that same ID for every build of a GUO revision.
A submodule pinned to the same commit also works with an adjusted import path.

```sh
git clone --filter=blob:none --no-checkout https://github.com/ultimate-dream/UltimateProtocol.git ../UltimateProtocol
git -C ../UltimateProtocol sparse-checkout set --no-cone '/LICENSE' '/integrations/' '/shared/**/*.cs'
git -C ../UltimateProtocol checkout --detach "${PROTOCOL_SHA:?set PROTOCOL_SHA to the reviewed commit}"
```

In `godot/GUO/GUO.csproj`, immediately before the closing project tag, add

```xml
<Import Project="../../../UltimateProtocol/integrations/GUO.targets" />
```

The import replaces the corresponding default compile items with links at
their existing project paths. The local copies can then be removed. A missing
dependency fails the build. Use GUO's normal build with its ClassicUO sources
ready. Preserve the BSD notice in source and binary distributions.

This example only changes source compilation. Remove legacy embedded
geometry resources separately and use the local geometry loader in GUO.
For the offline generators, use a separate checkout with the scripts and
shape overrides as described in [the generation guide](../scripts/README.md).
