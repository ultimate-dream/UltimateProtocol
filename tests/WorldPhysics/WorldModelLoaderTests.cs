using System.IO;
using Uohd.WorldModels;
using Xunit;

namespace WorldPhysics.Tests
{
    [Collection("WorldPhysicsGlobal")]
    public class WorldModelLoaderTests
    {
        private sealed class Pack
        {
            public int Attempts;
            public byte[] Bytes;
            public Stream Last;

            public static Stream Open(Pack pack, string path)
            {
                pack.Attempts++;
                pack.Last = pack.Bytes == null ? null : new MemoryStream(pack.Bytes, false);
                return pack.Last;
            }
        }

        private static byte[] Header()
        {
            var bytes = new byte[32];
            bytes[0] = (byte)'U';
            bytes[1] = (byte)'O';
            bytes[2] = (byte)'W';
            bytes[3] = (byte)'M';
            bytes[4] = 1;
            return bytes;
        }

        [Fact]
        public void ResolveUsesExplicitDirectoryThenClientThenReadyServer()
        {
            var env = WorldModelLoader.Resolve("override", "client", true, "server.bin");
            var client = WorldModelLoader.Resolve("", "client", true, "server.bin");
            var server = WorldModelLoader.Resolve(null, null, true, "server.bin");
            Assert.Equal(Path.Combine("override", "models.bin"), env.Path);
            Assert.Equal(Path.Combine("client", "world_models", "models.bin"), client.Path);
            Assert.Equal("server.bin", server.Path);
            Assert.True(env.Ready && client.Ready && server.Ready);
            Assert.NotEqual(env.Identity, client.Identity);
            Assert.NotEqual(client.Identity, server.Identity);
        }

        [Fact]
        public void StartupDoesNotConsumeAnAttemptAndReadyNullPathIsMissing()
        {
            var pack = new Pack { Bytes = Header() };
            var pending = WorldModelLoader.Resolve(null, null, false, "ignored");
            var initial = default(ModelLoadState);
            var result = WorldModelLoader.Ensure(pending, initial, pack, Pack.Open);
            Assert.False(WorldModelLoader.ShouldAttempt(pending, result.State));
            Assert.Null(result.State.AttemptedIdentity);
            Assert.Equal(ModelLoadStatus.None, result.Status);
            var missing = WorldModelLoader.Resolve(null, null, true, null);
            result = WorldModelLoader.Ensure(missing, result.State, pack, Pack.Open);
            Assert.Equal(ModelLoadStatus.Missing, result.Status);
            Assert.False(WorldModelLoader.ShouldAttempt(missing, result.State));
            Assert.Equal(0, pack.Attempts);
            var ready = WorldModelLoader.Resolve(null, null, true, "now.bin");
            result = WorldModelLoader.Ensure(ready, result.State, pack, Pack.Open);
            Assert.Equal(ModelLoadStatus.Loaded, result.Status);
            Assert.True(result.State.FromDisk);
            Assert.Empty(result.Data.Graphics);
            Assert.False(pack.Last.CanRead);
            Assert.Equal(1, pack.Attempts);
        }

        [Fact]
        public void RemovingOverrideBeforeServerStartupResetsSearchHistory()
        {
            var pack = new Pack();
            var directory = WorldModelLoader.Resolve("override", null, false, null);
            var pending = WorldModelLoader.Resolve(null, null, false, null);
            var missing = WorldModelLoader.Ensure(directory, default(ModelLoadState), pack, Pack.Open);
            var waiting = WorldModelLoader.Ensure(pending, missing.State, pack, Pack.Open);
            Assert.True(WorldModelLoader.ShouldAttempt(directory, waiting.State));
            pack.Bytes = Header();
            var loaded = WorldModelLoader.Ensure(directory, waiting.State, pack, Pack.Open);
            Assert.True(loaded.State.FromDisk);
            Assert.Null(WorldModelLoader.Ensure(pending, loaded.State, pack, Pack.Open).Data);
            Assert.Same(loaded.Data, WorldModelLoader.Ensure(pending, ModelLoadState.InMemory(loaded.Data), pack, Pack.Open).Data);
            Assert.Equal(2, pack.Attempts);
        }

        [Fact]
        public void RepairedPackRequiresIdentityChangeAfterEitherFailure()
        {
            foreach (byte[] bytes in new byte[][] { null, new byte[1] })
            {
                var pack = new Pack { Bytes = bytes };
                var first = WorldModelLoader.Resolve("a", null, false, null);
                var other = WorldModelLoader.Resolve("b", null, false, null);
                var failure = WorldModelLoader.Ensure(first, default(ModelLoadState), pack, Pack.Open);
                Assert.Equal(bytes == null ? ModelLoadStatus.Missing : ModelLoadStatus.Corrupt, failure.Status);
                Assert.Null(failure.Data);
                if (bytes != null)
                {
                    Assert.IsType<InvalidDataException>(failure.Error);
                    Assert.False(pack.Last.CanRead);
                }
                pack.Bytes = Header();
                var cached = WorldModelLoader.Ensure(first, failure.State, pack, Pack.Open);
                Assert.Equal(failure.Status, cached.Status);
                Assert.Null(cached.Error);
                Assert.Equal(1, pack.Attempts);
                var changed = WorldModelLoader.Ensure(other, cached.State, pack, Pack.Open);
                var retry = WorldModelLoader.Ensure(first, changed.State, pack, Pack.Open);
                Assert.Equal(ModelLoadStatus.Loaded, retry.Status);
                Assert.Equal(first.Path, retry.State.Path);
                Assert.Same(retry.Data, WorldModelLoader.Ensure(first, retry.State, pack, Pack.Open).Data);
                Assert.Equal(3, pack.Attempts);
            }
        }

        [Fact]
        public void FailedSwitchClearsDiskPayloadButPreservesInjectedData()
        {
            var injected = WorldModelData.FromModels(new RawModelSpec[0]);
            var pack = new Pack();
            var first = WorldModelLoader.Resolve("a", null, false, null);
            var next = WorldModelLoader.Resolve("b", null, false, null);
            var result = WorldModelLoader.Ensure(first, ModelLoadState.InMemory(injected), pack, Pack.Open);
            Assert.Same(injected, result.Data);
            Assert.False(result.State.FromDisk);
            pack.Bytes = new byte[1];
            result = WorldModelLoader.Ensure(next, result.State, pack, Pack.Open);
            Assert.Same(injected, result.Data);
            pack.Bytes = Header();
            result = WorldModelLoader.Ensure(first, result.State, pack, Pack.Open);
            Assert.NotSame(injected, result.Data);
            Assert.True(result.State.FromDisk);
            foreach (byte[] bytes in new byte[][] { null, new byte[1] })
            {
                pack.Bytes = bytes;
                var failed = WorldModelLoader.Ensure(next, result.State, pack, Pack.Open);
                Assert.Null(failed.Data);
                Assert.False(failed.State.FromDisk);
            }
        }

        [Fact]
        public void FacadePreservesInMemoryPackOnMissingServerSearchAndResetsOnClear()
        {
            var missing = WorldModelLoader.Resolve(null, null, true, null);
            try
            {
                var data = WorldModelData.FromModels(new RawModelSpec[0]);
                WorldModelCollision.Load(data);
                Assert.Same(data, WorldModelCollision.Ensure(missing).Data);
                Assert.True(WorldModelCollision.Loaded);
                Assert.Null(WorldModelCollision.LoadedPath);
                WorldModelCollision.Clear();
                Assert.Null(WorldModelCollision.Ensure(missing).Data);
                Assert.False(WorldModelCollision.Loaded);
            }
            finally { WorldModelCollision.Clear(); }
        }
    }
}
