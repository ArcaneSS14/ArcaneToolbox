using Moq;
using NUnit.Framework;
using Robust.Server.Configuration;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages;
using Robust.Shared.Replays;
using Robust.Shared.Timing;
using Robust.UnitTesting.Server;

namespace Robust.Shared.IntegrationTests.Configuration
{
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    [TestOf(typeof(ConfigurationManager))]
    internal sealed class ConfigurationManagerTest
    {
        [Test]
        public void TestSubscribeUnsubscribe()
        {
            var mgr = MakeCfg();

            mgr.RegisterCVar("foo.bar", 5);

            var lastValue = 0;
            var timesRan = 0;

            void ValueChanged(int value)
            {
                timesRan += 1;
                lastValue = value;
            }

            mgr.OnValueChanged<int>("foo.bar", ValueChanged);

            mgr.SetCVar("foo.bar", 2);

            Assert.That(timesRan, Is.EqualTo(1), "OnValueChanged did not run!");
            Assert.That(lastValue, Is.EqualTo(2), "OnValueChanged value was wrong!");

            mgr.UnsubValueChanged<int>("foo.bar", ValueChanged);

            Assert.That(timesRan, Is.EqualTo(1), "UnsubValueChanged did not unsubscribe!");
        }

        [Test]
        public void TestSubscribe_SubscribeMultipleThenUnsubscribe()
        {
            var mgr = MakeCfg();

            mgr.RegisterCVar("foo.bar", 5);

            var lastValueBar1 = 0;
            var lastValueBar2 = 0;
            var lastValueBar3 = 0;
            var lastValueBar4 = 0;

            var subscription = mgr.SubscribeMultiple()
                .OnValueChanged<int>("foo.bar", value => lastValueBar1 = value)
                .OnValueChanged<int>("foo.bar", value => lastValueBar2 = value)
                .OnValueChanged<int>("foo.bar", value => lastValueBar3 = value)
                .OnValueChanged<int>("foo.bar", value => lastValueBar4 = value);

            mgr.SetCVar("foo.bar", 1);

            Assert.That(lastValueBar1, Is.EqualTo(1), "OnValueChanged value was wrong!");
            Assert.That(lastValueBar2, Is.EqualTo(1), "OnValueChanged value was wrong!");
            Assert.That(lastValueBar3, Is.EqualTo(1), "OnValueChanged value was wrong!");
            Assert.That(lastValueBar4, Is.EqualTo(1), "OnValueChanged value was wrong!");

            subscription.Dispose();

            mgr.SetCVar("foo.bar", 10);

            Assert.That(lastValueBar1, Is.EqualTo(1), "OnValueChanged value was wrong!");
            Assert.That(lastValueBar2, Is.EqualTo(1), "OnValueChanged value was wrong!");
            Assert.That(lastValueBar3, Is.EqualTo(1), "OnValueChanged value was wrong!");
            Assert.That(lastValueBar4, Is.EqualTo(1), "OnValueChanged value was wrong!");
        }

        [Test]
        public void TestSubscribe_Unsubscribe()
        {
            var mgr = MakeCfg();

            mgr.RegisterCVar("foo.bar", 5);
            mgr.RegisterCVar("foo.foo", 2);

            var lastValueBar = 0;
            var lastValueFoo = 0;

            var subscription = mgr.SubscribeMultiple()
                .OnValueChanged<int>("foo.bar", value => lastValueBar = value)
                .OnValueChanged<int>("foo.foo", value => lastValueFoo = value);

            mgr.SetCVar("foo.bar", 1);
            mgr.SetCVar("foo.foo", 3);

            Assert.That(lastValueBar, Is.EqualTo(1), "OnValueChanged value was wrong!");
            Assert.That(lastValueFoo, Is.EqualTo(3), "OnValueChanged value was wrong!");

            subscription.Dispose();

            mgr.SetCVar("foo.bar", 10);
            mgr.SetCVar("foo.foo", 30);

            Assert.That(lastValueBar, Is.EqualTo(1), "OnValueChanged value was wrong!");
            Assert.That(lastValueFoo, Is.EqualTo(3), "OnValueChanged value was wrong!");
        }

        [Test]
        public void TestOverrideDefaultValue()
        {
            var mgr = MakeCfg();

            mgr.RegisterCVar("foo.bar", 5);

            var value = 0;
            mgr.OnValueChanged<int>("foo.bar", v => value = v);

            // Change default value, this fires the value changed callback.
            mgr.OverrideDefault("foo.bar", 10);

            Assert.That(value, Is.EqualTo(10));
            Assert.That(mgr.GetCVar<int>("foo.bar"), Is.EqualTo(10));

            // Modify the cvar programmatically, also fires the callback.
            mgr.SetCVar("foo.bar", 7);

            Assert.That(value, Is.EqualTo(7));
            Assert.That(mgr.GetCVar<int>("foo.bar"), Is.EqualTo(7));

            // We have a value set now, so changing the default won't do anything.
            mgr.OverrideDefault("foo.bar", 15);

            Assert.That(value, Is.EqualTo(7));
            Assert.That(mgr.GetCVar<int>("foo.bar"), Is.EqualTo(7));
        }

        [Test]
        public void ClientValuesKeepRegisteredTypeAndDoNotSurviveReconnect()
        {
            var net = new Mock<INetManager>();
            ProcessMessage<MsgConVars> receive = null!;
            net.Setup(n => n.RegisterNetMessage(It.IsAny<ProcessMessage<MsgConVars>?>(), It.IsAny<NetMessageAccept>()))
                .Callback<ProcessMessage<MsgConVars>?, NetMessageAccept>((handler, _) => receive = handler!);
            var sim = RobustServerSimulation.NewSimulation().RegisterDependencies(deps =>
                deps.RegisterInstance<INetManager>(net.Object, overwrite: true)).InitializeInstance();
            var cfg = sim.Resolve<IServerNetConfigurationManager>();
            cfg.SetupNetworking();
            const string name = "test.replication";
            cfg.RegisterCVar(name, 0, CVar.REPLICATED);
            var first = Mock.Of<INetChannel>();
            var other = Mock.Of<INetChannel>();
            void Connect(INetChannel peer) => net.Raise(n => n.Connected += null, new NetChannelArgs(peer));
            void Queue(INetChannel peer, object value) =>
                receive(new MsgConVars { MsgChannel = peer, NetworkedVars = [(name, value)] });

            Connect(first);
            Connect(other);
            Queue(first, 7);
            cfg.FlushMessages();
            Queue(first, "different type");
            cfg.FlushMessages();
            Assert.That(cfg.GetClientCVar<int>(first, name), Is.EqualTo(7));

            Queue(first, 11);
            Queue(other, 13);
            net.Raise(n => n.Disconnect += null, new NetDisconnectedArgs(first, "test"));
            Connect(first);
            cfg.FlushMessages();
            Assert.That(cfg.GetClientCVar<int>(first, name), Is.Zero);
            Assert.That(cfg.GetClientCVar<int>(other, name), Is.EqualTo(13));
        }

        private IConfigurationManager MakeCfg()
        {
            var collection = new DependencyCollection();
            collection.RegisterInstance<IReplayRecordingManager>(new Mock<IReplayRecordingManager>().Object);
            collection.RegisterInstance<INetManager>(new Mock<INetManager>().Object);
            collection.Register<ConfigurationManager, ServerNetConfigurationManager>();
            collection.Register<IServerNetConfigurationManager, ServerNetConfigurationManager>();
            collection.Register<IGameTiming, GameTiming>();
            collection.Register<ILogManager, LogManager>();
            collection.BuildGraph();

            return collection.Resolve<ConfigurationManager>();
        }
    }
}
