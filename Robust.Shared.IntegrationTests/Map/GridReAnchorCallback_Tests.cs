using System.Numerics;
using NUnit.Framework;
using Robust.Server.Physics;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Reflection;
using Robust.UnitTesting.Server;

namespace Robust.UnitTesting.Shared.Map;

[TestFixture]
internal sealed class GridReAnchorCallback_Tests
{
    [TestCase(false)]
    [TestCase(true)]
    public void ReAnchorHonoursNeighbourChanges(bool merge)
    {
        var sim = RobustServerSimulation.NewSimulation()
            .RegisterEntitySystems(factory => factory.LoadExtraSystemType<AnchorListener>())
            .InitializeInstance();
        sim.Resolve<IConfigurationManager>().SetCVar(CVars.GridSplitting, true);
        var entities = sim.Resolve<IEntityManager>();
        var maps = entities.System<SharedMapSystem>();
        var transforms = entities.System<SharedTransformSystem>();
        var mapId = sim.CreateMap().MapId;
        var source = maps.CreateGridEntity(mapId);
        for (var x = 0; x < 4; x++)
            maps.SetTile(source, new Vector2i(x, 0), new Tile(1));

        EntityUid SpawnAnchor()
        {
            var id = entities.SpawnAtPosition(null, new EntityCoordinates(source.Owner, 0.5f, 0.5f));
            Assert.That(transforms.AnchorEntity(id), Is.True);
            return id;
        }

        var redirectGrid = maps.CreateGridEntity(mapId);
        transforms.SetWorldPosition(redirectGrid.Owner, new Vector2(10, 0));
        maps.SetTile(redirectGrid, Vector2i.Zero, new Tile(1));

        var loose = SpawnAnchor();
        var neighbour = SpawnAnchor();
        var redirect = SpawnAnchor();
        var trigger = SpawnAnchor();
        var calls = 0;
        var otherTile = new Vector2i(3, 0);
        var listener = entities.System<AnchorListener>();
        listener.OnReanchoring = id =>
        {
            if (id != trigger)
                return;
            calls++;
            transforms.Unanchor(loose);
            if (merge)
                transforms.Unanchor(neighbour);
            else
                Assert.That(transforms.AnchorEntity((neighbour, entities.GetComponent<TransformComponent>(neighbour)), source, otherTile), Is.True);
        };

        var redirected = false;
        listener.OnAnchored = id =>
        {
            if (id != redirect || redirected)
                return;

            redirected = true;
            Assert.That(transforms.AnchorEntity((id, entities.GetComponent<TransformComponent>(id)),
                redirectGrid, Vector2i.Zero), Is.True);
        };

        if (merge)
        {
            var dest = maps.CreateGridEntity(mapId);
            maps.SetTile(dest, Vector2i.Zero, new Tile(1));
            entities.System<GridFixtureSystem>().Merge(dest.Owner, source.Owner, new Vector2i(0, 1),
                Angle.Zero, dest.Comp, source.Comp);
        }
        else
            maps.SetTile(source, new Vector2i(1, 0), Tile.Empty);

        var moved = entities.GetComponent<TransformComponent>(trigger);
        var detached = entities.GetComponent<TransformComponent>(loose);
        var other = entities.GetComponent<TransformComponent>(neighbour);
        Assert.Multiple(() =>
        {
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(moved.ParentUid, Is.Not.EqualTo(source.Owner));
            Assert.That(moved.Anchored, Is.True);
            Assert.That(detached.ParentUid, Is.EqualTo(moved.ParentUid));
            Assert.That(detached.Anchored, Is.False);
            Assert.That(other.ParentUid, Is.EqualTo(merge ? moved.ParentUid : source.Owner));
            Assert.That(other.Anchored, Is.EqualTo(!merge));
            var redirectedTransform = entities.GetComponent<TransformComponent>(redirect);
            Assert.That(redirected, Is.True);
            Assert.That(redirectedTransform.ParentUid, Is.EqualTo(redirectGrid.Owner));
            Assert.That(redirectedTransform.Anchored, Is.True);
            if (!merge)
                Assert.That(maps.TileIndicesFor(source, other.Coordinates), Is.EqualTo(otherTile));
        });
        maps.DeleteMap(mapId);
    }

    [Reflect(false)]
    private sealed class AnchorListener : EntitySystem
    {
        public Action<EntityUid>? OnReanchoring;
        public Action<EntityUid>? OnAnchored;

        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<AnchorStateChangedEvent>(OnAnchor);
        }

        private void OnAnchor(ref AnchorStateChangedEvent args)
        {
            if (args.Anchored)
                OnAnchored?.Invoke(args.Entity);
            else if (args.Reanchoring)
                OnReanchoring?.Invoke(args.Entity);
        }
    }
}
