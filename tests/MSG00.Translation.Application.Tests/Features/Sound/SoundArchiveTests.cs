using MSG00.Translation.Application.Features.Sound;

namespace MSG00.Translation.Application.Tests.Features.Sound;

public class SoundArchiveTests
{
    private static readonly byte[] First = SoundFileBuilder.Sseq(0xFF);
    private static readonly byte[] Second = SoundFileBuilder.Sseq(0x80, 0x30, 0xFF);

    [Fact]
    public void Read_ListsSequencesByName()
    {
        var archive = SoundArchive.Read(SoundFileBuilder.Sdat(("BGM_001", First), ("BGM_002", Second)));

        archive.Sequences.Select(x => x.Name).ShouldBe(["BGM_001", "BGM_002"]);
        archive.SequenceData(archive.Sequence("BGM_002")).ShouldBe(Second);
    }

    [Fact]
    public void ReplaceSequence_AppendsTheFile_AndKeepsTheOthers()
    {
        var sdat = SoundFileBuilder.Sdat(("BGM_001", First), ("BGM_002", Second));
        var archive = SoundArchive.Read(sdat);
        var replacement = SoundFileBuilder.Sseq(0x80, 0x60, 0x80, 0x60, 0xFF);

        var replaced = archive.ReplaceSequence(archive.Sequence("BGM_001"), replacement);

        var read = SoundArchive.Read(replaced);
        read.SequenceData(read.Sequence("BGM_001")).ShouldBe(replacement);
        read.SequenceData(read.Sequence("BGM_002")).ShouldBe(Second);
        BitConverter.ToInt32(replaced, 0x08).ShouldBe(replaced.Length);
        (BitConverter.ToInt32(replaced, 0x28) + BitConverter.ToInt32(replaced, 0x2C)).ShouldBe(replaced.Length);
        (replaced.Length - replacement.Length).ShouldBeGreaterThanOrEqualTo(sdat.Length);
        ((replaced.Length - replacement.Length) % 0x20).ShouldBe(0);
    }

    [Fact]
    public void Sequence_Unknown_Throws()
    {
        var archive = SoundArchive.Read(SoundFileBuilder.Sdat(("BGM_001", First)));

        Should.Throw<InvalidDataException>(() => archive.Sequence("BGM_999"));
    }

    [Fact]
    public void Read_NoSdat_Throws()
    {
        Should.Throw<InvalidDataException>(() => SoundArchive.Read(new byte[128]));
    }
}
