using System;
using System.Collections.Generic;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Serialization;

namespace Robust.UnitTesting.Shared.GameState;

internal sealed partial class SessionNetworkEventTest : RobustIntegrationTest
{
    [Test]
    public async Task ReusedSessionFactoriesPreserveTypesAndSender()
    {
        await using var pair = await StartConnectedPair();
        var (server, client) = (pair.Server, pair.Client);

        for (var i = 0; i < 20 && client.Session == null; i++)
            await RunTicksSync(server, client, 1);

        Assert.That(client.Session, Is.Not.Null);
        var session = server.PlayerMan.Sessions[0];

        await client.WaitPost(() =>
        {
            var network = client.EntMan.EntityNetManager;
            network.SendSystemNetworkMessage(new FirstMessage { Value = 1 });
            network.SendSystemNetworkMessage(new SecondMessage { Value = 2 });
            network.SendSystemNetworkMessage(new FirstMessage { Value = 3 });
        });

        var system = server.System<SessionTestSystem>();
        for (var i = 0; i < 20 && system.Received.Count < 3; i++)
            await RunTicksSync(server, client, 1);

        Assert.Multiple(() =>
        {
            Assert.That(system.Received, Is.EqualTo(new[]
            {
                (typeof(FirstMessage), 1),
                (typeof(SecondMessage), 2),
                (typeof(FirstMessage), 3)
            }));
            Assert.That(system.Plain, Is.EqualTo(new[] { 1, 3 }));
            Assert.That(system.Senders, Has.Count.EqualTo(3));
            Assert.That(system.Senders, Has.All.EqualTo(session));
        });
    }

    [Serializable, NetSerializable]
    public sealed class FirstMessage : EntityEventArgs
    {
        public int Value;
    }

    [Serializable, NetSerializable]
    public sealed class SecondMessage : EntityEventArgs
    {
        public int Value;
    }

    public sealed class SessionTestSystem : EntitySystem
    {
        public readonly List<(Type Type, int Value)> Received = new();
        public readonly List<int> Plain = new();
        public readonly List<ICommonSession> Senders = new();

        public override void Initialize()
        {
            SubscribeNetworkEvent<FirstMessage>(OnFirst);
            SubscribeNetworkEvent<SecondMessage>(OnSecond);
            SubscribeNetworkEvent<FirstMessage>(OnPlain);
        }

        private void OnFirst(FirstMessage message, EntitySessionEventArgs args)
        {
            Received.Add((typeof(FirstMessage), message.Value));
            Senders.Add(args.SenderSession);
        }

        private void OnSecond(SecondMessage message, EntitySessionEventArgs args)
        {
            Received.Add((typeof(SecondMessage), message.Value));
            Senders.Add(args.SenderSession);
        }

        private void OnPlain(FirstMessage message) => Plain.Add(message.Value);
    }
}
