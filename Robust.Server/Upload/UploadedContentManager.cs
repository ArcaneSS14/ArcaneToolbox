using System.Collections.Generic;
using Robust.Server.Player;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Robust.Server.Upload;

/// <summary>
/// Responsible for sending uploaded content to clients when they connect.
/// </summary>
internal sealed partial class UploadedContentManager
{
    [Dependency] private IServerNetManager _netManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private GamePrototypeLoadManager _prototypeLoadManager = default!;
    [Dependency] private NetworkResourceManager _networkResourceManager = default!;

    private readonly HashSet<INetChannel> _waitingForInitialResources = new();

    public void Initialize()
    {
        _netManager.Connected += NetManagerOnConnected;
        _netManager.Disconnect += (_, e) => _waitingForInitialResources.Remove(e.Channel);
        _networkResourceManager.AckReceived += OnAckReceived;
    }

    private void OnAckReceived(INetChannel channel, int ack)
    {
        if (ack != NetworkResourceManager.AckInitial || !_waitingForInitialResources.Remove(channel))
            return;

        ResourcesReady(channel);
    }

    private void NetManagerOnConnected(object? sender, NetChannelArgs e)
    {
        // This just shells out to the other managers, ensuring they are ordered properly.
        // Resources must be done before prototypes.
        var sentAny = _networkResourceManager.SendToNewUser(e.Channel);
        if (sentAny)
            _waitingForInitialResources.Add(e.Channel);
        else
            ResourcesReady(e.Channel);
    }

    private void ResourcesReady(INetChannel channel)
    {
        _prototypeLoadManager.SendToNewUser(channel);
        _playerManager.MarkPlayerResourcesSent(channel);
    }
}
