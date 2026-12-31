using Moq;
using NUnit.Framework;
using Robust.Server.GameStates;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Is = NUnit.Framework.Is;

namespace Robust.Server.IntegrationTests.GameStates;

public sealed class PvsSerializationTest : RobustIntegrationTest
{
    [Test]
    public async Task FailedSerializationDoesNotPublishStateOrAck()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        await RunTicksSync(server, client, 10);

        await server.WaitAssertion(() =>
        {
            var pvs = server.System<PvsSystem>();
            using var memory = new ResizableMemoryRegion<PvsData>(1, 1);
            var session = new PvsSession(server.PlayerMan.Sessions.Single(), memory, pvs.SentHistorySize);

            var ack = new GameTick(1);
            var sendTick = new GameTick(2);
            session.LastReceivedAck = ack;
            session.FromTick = GameTick.Zero;
            session.RequestedFull = true;
            session.ForceSendReliably = true;
            session.Deletions.Add(new NetEntity(1));
            var changes = new List<ComponentChange> { new(1, null, sendTick) };
            var netComps = new HashSet<ushort> { 1 };
            var entity = new EntityState(new NetEntity(2), changes, sendTick, netComps);
            session.States.Add(entity);

            var state = new GameState(session.FromTick, sendTick, 0,
                session.States, session.PlayerStates, session.Deletions);

            var serializer = new Mock<IRobustSerializer>();
            serializer.Setup(s => s.SerializeDirect(It.IsAny<Stream>(), state))
                .Callback<Stream, GameState>((stream, _) =>
                {
                    stream.WriteByte(0xAA);
                    throw new InvalidOperationException("Failed to serialize state.");
                });

            Assert.Throws<InvalidOperationException>(() => pvs.SerializeSessionState(session, state, serializer.Object));
            Assert.That(session.StateStream, Is.Null);
            Assert.That(session.Deletions, Is.Empty);
            Assert.That(session.States, Is.Empty);
            Assert.That(changes, Is.Empty);
            Assert.That(netComps, Is.Empty);
            Assert.That(entity.NetComponents, Is.Null);

            // A failed full-state serialization must not advance the server's acknowledgement.
            var pending = pvs.PendingAcks.Contains(session.Session);
            using var compression = new ZStdCompressionContext();
            pvs.SendSessionState(session, compression, sendTick);

            Assert.That(session.LastReceivedAck, Is.EqualTo(ack));
            Assert.That(session.RequestedFull, Is.True);
            Assert.That(pvs.PendingAcks.Contains(session.Session), Is.EqualTo(pending));

            // The session-owned buffer must be reset before the next serialization.
            serializer.Setup(s => s.SerializeDirect(It.IsAny<Stream>(), state))
                .Callback<Stream, GameState>((stream, _) =>
                {
                    Assert.That(stream.Length, Is.Zero);
                    Assert.That(stream.Position, Is.Zero);
                    stream.WriteByte(0xBB);
                });

            pvs.SerializeSessionState(session, state, serializer.Object);

            Assert.That(session.StateStream, Is.Not.Null);
            Assert.That(session.StateStream!.ToArray(), Is.EqualTo(new byte[] { 0xBB }));
        });
    }
}
