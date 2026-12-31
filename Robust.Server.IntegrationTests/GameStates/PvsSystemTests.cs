using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Server.GameStates;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;

namespace Robust.UnitTesting.Server.GameStates;

public sealed class PvsSystemTests : RobustIntegrationTest
{
    [Test]
    public async Task SparseGridChunksKeepVisibilityOrder()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        await RunTicksSync(server, client, 10);

        var left = new Vector2i(-1, 0);
        var right = Vector2i.Zero;
        var outside = new Vector2i(3, 0);
        EntityUid grid = default;
        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(CVars.NetPVS, true);
            server.CfgMan.SetCVar(CVars.NetPvsAsync, false);
            var viewSize = 2 * PvsSystem.ChunkSize;
            server.CfgMan.SetCVar(CVars.NetMaxUpdateRange, viewSize);
            server.CfgMan.SetCVar(CVars.NetPvsPriorityRange, viewSize);

            var maps = server.System<SharedMapSystem>();
            maps.CreateMap(out var mapId);
            var gridComp = maps.CreateGridEntity(mapId);
            grid = gridComp.Owner;
            maps.SetTile(gridComp, Vector2i.Zero, new Tile(1));

            // Populate in reverse coordinate order and include a chunk outside view.
            var chunkEntities = server.System<ChunkEntitySystem>();
            chunkEntities.GetOrCreateChunk(grid, right);
            chunkEntities.GetOrCreateChunk(grid, outside);
            chunkEntities.GetOrCreateChunk(grid, left);

            var player = server.EntMan.SpawnAttachedTo(null, new EntityCoordinates(grid, new Vector2(0.5f, 0.5f)));
            var session = server.PlayerMan.Sessions.Single();
            server.PlayerMan.SetAttachedEntity(session, player);
            server.PlayerMan.JoinGame(session);
        });

        await RunTicksSync(server, client, 10);

        await server.WaitAssertion(() =>
        {
            var pvs = server.System<PvsSystem>();
            var data = pvs.PlayerData[server.PlayerMan.Sessions.Single()];
            pvs.GetVisibleChunks();
            try
            {
                var indices = data.ChunkSet
                    .Where(chunk => chunk.Location.Uid == grid)
                    .Select(chunk => chunk.Location.Indices)
                    .ToArray();

                Assert.That(indices, Is.EqualTo(new[] { left, right }));
            }
            finally
            {
                pvs.ProcessVisibleChunksSequential();
                data.ChunkSet.Clear();
            }
        });
    }

    /// <summary>
    /// Checks that there are no issues when an entity changes PVS chunk location multiple times in a single tick.
    /// </summary>
    [Test]
    public async Task TestMultipleIndexChange()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        var sEntMan = server.ResolveDependency<IEntityManager>();
        var confMan = server.ResolveDependency<IConfigurationManager>();
        var sPlayerMan = server.ResolveDependency<ISharedPlayerManager>();
        var xforms = sEntMan.System<SharedTransformSystem>();
        var maps = sEntMan.System<SharedMapSystem>();

        var cEntMan = client.ResolveDependency<IEntityManager>();
        var cPlayerMan = client.ResolveDependency<ISharedPlayerManager>();

        server.Post(() => confMan.SetCVar(CVars.NetPVS, true));

        await RunTicksSync(server, client, 10);

        // Set up map and grid
        EntityUid grid = default;
        EntityUid map = default;
        await server.WaitPost(() =>
        {
            map = server.System<SharedMapSystem>().CreateMap(out var mapId);
            var gridComp = maps.CreateGridEntity(mapId);
            maps.SetTile(gridComp, Vector2i.Zero, new Tile(1));
            grid = gridComp.Owner;
        });

        // Spawn player entity on grid 1
        EntityUid player = default;
        EntityUid other = default;
        TransformComponent otherXform = default!;
        var gridCoords = new EntityCoordinates(grid, new Vector2(0.5f, 0.5f));
        var mapCoords = new EntityCoordinates(map, new Vector2(2, 2));
        await server.WaitPost(() =>
        {
            player = sEntMan.SpawnAttachedTo(null, gridCoords);
            other = sEntMan.SpawnAttachedTo(null, gridCoords);
            otherXform = sEntMan.GetComponent<TransformComponent>(other);

            // Ensure map PVS chunk is not empty
            sEntMan.SpawnAttachedTo(null, mapCoords);

            // Attach player.
            var session = sPlayerMan.Sessions.First();
            server.PlayerMan.SetAttachedEntity(session, player);
            sPlayerMan.JoinGame(session);
        });

        await RunTicksSync(server, client, 10);

        // Check player got properly attached
        await client.WaitPost(() =>
        {
            var ent = cEntMan.GetNetEntity(cPlayerMan.LocalEntity);
            Assert.That(ent, Is.EqualTo(sEntMan.GetNetEntity(player)));
        });

        // Move the player off-grid and back onto the grid in the same tick
        xforms.SetCoordinates(other, otherXform, mapCoords);
        xforms.SetCoordinates(other, otherXform, gridCoords);

        // Run for a few ticks. The test just checks that no PVS asserts/errors happen.
        await RunTicksSync(server, client, 10);

        // Repeat but in the opposite direction ( map -> grid -> map )
        // first move to map and wait a bit.
        xforms.SetCoordinates(other, otherXform, mapCoords);
        await RunTicksSync(server, client, 10);

        // Move to and off grid in the same tick
        xforms.SetCoordinates(other, otherXform, gridCoords);
        xforms.SetCoordinates(other, otherXform, mapCoords);

        // wait for errors.
        await RunTicksSync(server, client, 10);

    }
}

