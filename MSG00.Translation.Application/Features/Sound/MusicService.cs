using Microsoft.Extensions.Logging;
using MSG00.Translation.Application.Features.Rom;

namespace MSG00.Translation.Application.Features.Sound;

public interface IMusicService
{
    /// <summary>reads a sequence from the sound archive of the opened ROM, including replaced files</summary>
    Sequence ReadSequence(string name);

    /// <summary>writes the sequence (with its repeat) into the sound archive of the ROM kept in memory</summary>
    void ReplaceSequence(string name, Sequence sequence);
}

internal sealed class MusicService : IMusicService
{
    private readonly IRomService _romService;
    private readonly ILogger<MusicService> _logger;

    public MusicService(IRomService romService, ILogger<MusicService> logger)
    {
        _romService = romService;
        _logger = logger;
    }

    public Sequence ReadSequence(string name)
    {
        var archive = ReadArchive();
        return Sequence.Read(archive.SequenceData(archive.Sequence(name)));
    }

    public void ReplaceSequence(string name, Sequence sequence)
    {
        var archive = ReadArchive();
        _romService.ReplaceFile(RomPaths.SoundArchive, archive.ReplaceSequence(archive.Sequence(name), sequence.Write()));
        _logger.LogInformation("Replaced sequence {Name} ({Repeats}, {Seconds:F1} s)", name, sequence.Repeats.Count == 0 ? "no repeat" : string.Join(", ", sequence.Repeats), sequence.Seconds());
    }

    private SoundArchive ReadArchive()
    {
        using var stream = _romService.OpenFile(RomPaths.SoundArchive);
        var sdat = new byte[stream.Length];
        stream.ReadExactly(sdat);
        return SoundArchive.Read(sdat);
    }
}
