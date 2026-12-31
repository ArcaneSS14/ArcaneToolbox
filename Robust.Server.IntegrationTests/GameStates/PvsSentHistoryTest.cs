using NUnit.Framework;
using Robust.Server.GameStates;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting;
using Is = Robust.UnitTesting.Is;

namespace Robust.Server.IntegrationTests.GameStates;

public sealed class PvsSentHistoryTest : RobustIntegrationTest
{
    /// <summary>
    /// Checks that an ack from a high-ping client marks entities as acked as long as it is within <see cref="CVars.NetForceAckThreshold"/>.
    /// </summary>
    [Test]
    [TestCase(10, false)]
    [TestCase(60, false)]
    [TestCase(90, false)]
    [TestCase(60, true)]
    public async Task LateAckMarksEntitiesAcked(int threshold, bool staleOverflow)
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        var sEntMan = server.EntMan;
        var sPlayerMan = server.PlayerMan;
        var pvs = server.System<PvsSystem>();

        server.Post(() => server.CfgMan.SetCVar(CVars.NetPVS, true));
        await RunTicksSync(server, client, 10);

        EntityUid sEnt = default;
        await server.WaitPost(() =>
        {
            var map = server.System<SharedMapSystem>().CreateMap();
            var coords = new EntityCoordinates(map, default);
            var player = sEntMan.SpawnAttachedTo(null, coords);
            sEnt = sEntMan.SpawnAttachedTo(null, coords);
            var session = sPlayerMan.Sessions.First();
            sPlayerMan.SetAttachedEntity(session, player);
            sPlayerMan.JoinGame(session);
        });

        await RunTicksSync(server, client, 40);

        await server.WaitPost(() => server.CfgMan.SetCVar(CVars.NetForceAckThreshold, threshold));

        // Only run the server from here so that the client stops acking.
        await server.WaitRunTicks(3);

        var session = sPlayerMan.Sessions.First();
        var data = pvs.PlayerData[session];
        var lastAck = data.LastReceivedAck;

        // The oldest unacked state is kept separately if the history overflows so use the one after it.
        var sentTick = lastAck + 2;
        Assert.That(data.PreviouslySent.Capacity, NUnit.Framework.Is.EqualTo(pvs.SentHistorySize));

        // Run up to the tick before the server would force an ack.
        var lastSent = data.PreviouslySent.Keys.Max();
        await server.WaitRunTicks((int) (lastAck.Value + (uint) threshold - lastSent.Value));
        Assert.That(data.LastReceivedAck, NUnit.Framework.Is.EqualTo(lastAck));
        Assert.That(data.Overflow, NUnit.Framework.Is.Null);

        await server.WaitPost(() =>
        {
            if (staleOverflow)
            {
                // Seed the independently owned older entry while the exact ack target remains in history.
                Assert.That(data.PreviouslySent.ContainsKey(sentTick), NUnit.Framework.Is.True);
                data.Overflow = (lastAck + 1, new());
            }

            pvs.OnClientAck(session, sentTick);
        });
        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            Assert.That(data.LastReceivedAck, NUnit.Framework.Is.EqualTo(sentTick));
            Assert.That(data.LastClientAck, NUnit.Framework.Is.EqualTo(sentTick));
            var index = sEntMan.GetComponent<MetaDataComponent>(sEnt).PvsData;
            Assert.That(data.DataMemory.GetRef(index.Index).EntityLastAcked, NUnit.Framework.Is.EqualTo(sentTick));

            // Record an actual ACK even if a reliable send already advanced the server's baseline.
            var optimisticAck = sentTick + 2;
            data.LastReceivedAck = optimisticAck;
            try
            {
                var pending = pvs.PendingAcks.Contains(session);
                pvs.OnClientAck(session, sentTick + 1);
                Assert.That(data.LastReceivedAck, NUnit.Framework.Is.EqualTo(optimisticAck));
                Assert.That(data.LastClientAck, NUnit.Framework.Is.EqualTo(sentTick + 1));
                Assert.That(pvs.PendingAcks.Contains(session), NUnit.Framework.Is.EqualTo(pending));

                pvs.OnClientAck(session, sentTick);
                Assert.That(data.LastClientAck, NUnit.Framework.Is.EqualTo(sentTick + 1));
            }
            finally
            {
                data.LastReceivedAck = sentTick;
                data.LastClientAck = sentTick;
            }
        });
    }
}
