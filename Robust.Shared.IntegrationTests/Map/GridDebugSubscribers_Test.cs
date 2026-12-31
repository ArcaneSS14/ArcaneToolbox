using Moq;
using NUnit.Framework;
using Robust.Server.Physics;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;
using Robust.UnitTesting.Server;

namespace Robust.UnitTesting.Shared.Map;

[TestFixture]
internal sealed class GridDebugSubscribers_Test
{
    [Test]
    public void DisconnectRemovesOnlyDisconnectedSubscriber()
    {
        var sim = RobustServerSimulation.NewSimulation().InitializeInstance();
        var grids = sim.Resolve<IEntityManager>().System<GridFixtureSystem>();
        var players = Mock.Get(sim.Resolve<IPlayerManager>());
        var first = Mock.Of<ICommonSession>();
        var second = Mock.Of<ICommonSession>();

        grids.AddDebugSubscriber(first);
        grids.AddDebugSubscriber(second);

        players.Raise(manager => manager.PlayerStatusChanged += null,
            new SessionStatusEventArgs(first, SessionStatus.Connected, SessionStatus.InGame));
        Assert.That(grids.IsSubscribed(first), Is.True);

        players.Raise(manager => manager.PlayerStatusChanged += null,
            new SessionStatusEventArgs(first, SessionStatus.InGame, SessionStatus.Disconnected));

        Assert.Multiple(() =>
        {
            Assert.That(grids.IsSubscribed(first), Is.False);
            Assert.That(grids.IsSubscribed(second), Is.True);
        });
    }
}
