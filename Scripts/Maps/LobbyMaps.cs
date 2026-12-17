using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class LobbyManager
{
    internal ArenaMap SelectedMap { get; private set; }

    private byte[] _mapBytes = System.Array.Empty<byte>();
    private readonly HashSet<long> _mapAcks = new();
    private readonly List<string> _mapIds = new()
    {
        null
    };
    private long _mapRevision;
    private OptionButton _maps;
    private Button _keepMap;
    private Label _mapStatus;
    private void SetupMaps()
    {
        var grid = _deckSelect.GetParent();
        grid.AddChild(new Label { Text = "Arena", HorizontalAlignment = HorizontalAlignment.Right });
        var row = new HBoxContainer();
        grid.AddChild(row);
        _maps = new OptionButton
        {
            Disabled = !Multiplayer.IsServer(),
            CustomMinimumSize = new(185, 0)
        };
        row.AddChild(_maps);
        _maps.AddItem("Original arena");
        _keepMap = new Button
        {
            Text = "Save a copy",
            Visible = false
        };
        row.AddChild(_keepMap);
        _mapStatus = new Label();
        row.AddChild(_mapStatus);
        _keepMap.Pressed += () =>
        {
            try
            {
                ArenaLibrary.Save(SelectedMap);
                _keepMap.Disabled = true;
                _mapStatus.Text = "Saved";
            }
            catch (Exception e)
            {
                _mapStatus.Text = e.Message;
            }
        };
        _maps.ItemSelected += index =>
        {
            if (_network.Role == SessionRole.ListenServer) SelectMap(1, (int)index);
            else RpcId(1, MethodName.RequestMap, (int)index);
        };
        if (!_network.Authority) return;
        foreach (string id in ArenaLibrary.Entries())
        {
            try
            {
                _maps.AddItem(ArenaLibrary.Load(id).Name);
                _mapIds.Add(id);
            }
            catch (Exception e)
            {
                GD.PushWarning(e.Message);
            }
        }

    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestMap(int index) => SelectMap(Multiplayer.GetRemoteSenderId(), index);

    private int acceptedMap;
    private void SelectMap(long peer, int index)
    {
        if (!_network.PermitChange(peer, "settings", 5)) return;
        if (peer != _network.OwnerPeerId || _network.Phase != SessionPhase.Lobby || index < 0 || index >= _mapIds.Count)
        {
            _network.Reject(peer, "Arena change rejected.");
            return;
        }
        try
        {
            SelectedMap = index == 0 ? null : ArenaLibrary.Load(_mapIds[(int)index]);
            acceptedMap = index;
            _mapStatus.Text = "";
        }
        catch (Exception error)
        {
            _maps.Select(acceptedMap);
            _network.Reject(peer, "The selected arena could not be loaded.");
            GD.PushWarning(error.Message);
            return;
        }

        _mapBytes = SelectedMap?.Pack() ?? System.Array.Empty<byte>();
        _mapRevision++;
        _mapAcks.Clear();
        foreach (int recipient in Multiplayer.GetPeers())
            SendMap(recipient);
        _network.Unready();
    }

    private void SendMap(long peer)
    {
        if (peer != Multiplayer.GetUniqueId())
            RpcId(peer, MethodName.ReceiveArena, _mapRevision, _mapBytes, acceptedMap, Enumerable.Range(0, _maps.ItemCount).Select(_maps.GetItemText).ToArray());
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveArena(long revision, byte[] bytes, int selected, string[] names)
    {
        try
        {
            SelectedMap = bytes.Length == 0 ? null : ArenaMap.Read(bytes);
            _maps.Clear();
            foreach (var name in names) _maps.AddItem(name);
            acceptedMap = selected;
            _maps.Select(acceptedMap);
            _mapStatus.Text = "";
            _keepMap.Visible = SelectedMap != null;
            _keepMap.Disabled = false;
            RpcId(1, MethodName.AcknowledgeArena, revision);
        }
        catch (Exception e)
        {
            SelectedMap = null;
            _keepMap.Visible = false;
            _mapStatus.Text = e.Message;
        }
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AcknowledgeArena(long revision)
    {
        if (_network.Phase == SessionPhase.Lobby && _network.Permit(Multiplayer.GetRemoteSenderId(), "mapAck", 12) && revision == _mapRevision)
        {
            _mapAcks.Add(Multiplayer.GetRemoteSenderId());
            if (_mapStatus.Text == "Waiting for map download")
                _mapStatus.Text = "";
        }
    }
}
