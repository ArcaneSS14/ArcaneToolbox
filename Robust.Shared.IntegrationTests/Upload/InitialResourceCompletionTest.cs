using System.IO;
using Moq;
using NUnit.Framework;
using Robust.Server.Player;
using Robust.Server.Upload;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;
using Robust.Shared.Upload;
using Robust.Shared.Utility;
using Robust.UnitTesting.Server;

namespace Robust.Shared.IntegrationTests.Upload;

[TestFixture]
internal sealed class InitialResourceCompletionTest
{
    [Test]
    public void NoFilesAndCompletedTransferEachMarkReadyOnce()
    {
        var net = new Mock<IServerNetManager>();
        ProcessMessage<NetworkResourceAckMessage> complete = null!;
        net.Setup(n => n.RegisterNetMessage(It.IsAny<ProcessMessage<NetworkResourceAckMessage>?>(), It.IsAny<NetMessageAccept>()))
            .Callback<ProcessMessage<NetworkResourceAckMessage>?, NetMessageAccept>((handler, _) => complete = handler!);
        var players = new Mock<IPlayerManager>();
        var transfer = new Mock<ITransferManager>();
        transfer.Setup(t => t.StartTransfer(It.IsAny<INetChannel>(), It.IsAny<TransferStartInfo>()))
            .Returns(() => new MemoryStream());
        var sim = RobustServerSimulation.NewSimulation().RegisterDependencies(deps =>
        {
            deps.RegisterInstance<INetManager>(net.Object, overwrite: true);
            deps.RegisterInstance<IServerNetManager>(net.Object, overwrite: true);
            deps.RegisterInstance<IPlayerManager>(players.Object, overwrite: true);
            deps.RegisterInstance<ITransferManager>(transfer.Object, overwrite: true);
            deps.Register(typeof(NetworkResourceManager));
            deps.Register(typeof(GamePrototypeLoadManager));
            deps.Register(typeof(UploadedContentManager));
        }).InitializeInstance();

        var resources = sim.Resolve<NetworkResourceManager>();
        resources.Initialize();
        sim.Resolve<UploadedContentManager>().Initialize();
        var first = Mock.Of<INetChannel>();
        net.Raise(n => n.Connected += null, new NetChannelArgs(first));
        players.Verify(p => p.MarkPlayerResourcesSent(first), Times.Once);

        resources.StoreFile(new ResPath("sample.txt"), [1]);
        var second = Mock.Of<INetChannel>();
        net.Raise(n => n.Connected += null, new NetChannelArgs(second));
        players.Verify(p => p.MarkPlayerResourcesSent(second), Times.Never);
        var completion = new NetworkResourceAckMessage { MsgChannel = second, Key = NetworkResourceManager.AckInitial };
        complete(completion);
        complete(completion);
        players.Verify(p => p.MarkPlayerResourcesSent(second), Times.Once);
    }
}
