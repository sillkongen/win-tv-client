using System.ComponentModel;
using System.Runtime.CompilerServices;
using WinTvClient.Services;

namespace WinTvClient.Models;

public class ChannelViewModel : INotifyPropertyChanged
{
    public Channel Channel { get; }
    public int     Index   { get; }

    StreamStatus _status = StreamStatus.Unknown;
    public StreamStatus Status
    {
        get => _status;
        set { _status = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsDead)); }
    }

    public bool IsDead => _status == StreamStatus.Dead;

    public string? Name   => Channel.Name;
    public string? Number => Channel.Number?.ToString();
    public string  Group  => Channel.Group;

    public ChannelViewModel(Channel channel, int index)
    {
        Channel = channel;
        Index   = index;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
