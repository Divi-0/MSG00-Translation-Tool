using System;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MSG00.Translation.Application.Features.Sound;

namespace MSG00.Translation.UI.Models;

/// <summary>
/// One "repeat bars … to … n more times" row of the prologue music. Bars count from 1 and refer to the original song.
/// </summary>
public sealed class BarRepeatRow : NotifyBase
{
    public const int MaxTimes = 50;

    private readonly Sequence _music;
    private readonly Action<BarRepeatRow> _remove;

    public BarRepeatRow(Sequence music, BarRepeat? repeat, Action<BarRepeatRow> remove)
    {
        _music = music;
        _remove = remove;
        _from = repeat?.FromBar + 1;
        _to = repeat?.ToBar;
        _times = repeat?.Times ?? 1;
    }

    /// <summary>raised when the bars or the number of times change</summary>
    public event EventHandler? Changed;

    /// <summary>the last bar holds the ending and is never repeated</summary>
    public int MaxBar => Math.Max(1, _music.Bars - 1);

    private decimal? _from;
    /// <summary>first repeated bar</summary>
    public decimal? From
    {
        get => _from;
        set => SetBars(ref _from, value);
    }

    private decimal? _to;
    /// <summary>last repeated bar</summary>
    public decimal? To
    {
        get => _to;
        set => SetBars(ref _to, value);
    }

    private decimal? _times;
    /// <summary>how often the bars are played again (1 = twice in total)</summary>
    public decimal? Times
    {
        get => _times;
        set => SetBars(ref _times, value);
    }

    /// <summary>null while the row is incomplete</summary>
    public BarRepeat? Repeat => From is { } from && To is { } to
        ? new BarRepeat((int)from - 1, (int)to, (int)Math.Clamp(Times ?? 1, 1, MaxTimes))
        : null;

    /// <summary>where the bars are in the original song</summary>
    public string TimeText => Repeat is { } repeat && repeat.Bars > 0 && repeat.ToBar <= _music.Bars
        ? $"{Minutes(_music.BarStartSeconds(repeat.FromBar))}–{Minutes(_music.BarStartSeconds(repeat.ToBar))} in the song"
        : string.Empty;

    public ICommand RemoveCommand => new RelayCommand(() => _remove(this));

    private void SetBars(ref decimal? field, decimal? value, [CallerMemberName] string? propertyName = null)
    {
        if (SetProperty(ref field, value, propertyName))
        {
            RaisePropertyChanged(nameof(Repeat));
            RaisePropertyChanged(nameof(TimeText));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static string Minutes(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.f");
}
