# Sound: lengthening the music of a scene

Findings from October 2026 (BizHawk with melonDS, RAM dumps and sound channel registers).
`Features/Sound` lengthens a song by playing some of its bars again; the prologue editor uses it ("Repeat bars" rows).

## Files (confirmed)

All sound is in `Snd/sound_data.sdat` (18.6 MB):

| Record | Count | Content |
|---|---|---|
| SEQ | 23 | `BGM_001` … `BGM_023`, all background music, as note sequences (SSEQ) |
| BANK / WAVEARC | 24 / 24 | instruments (SBNK) and their samples (SWAR, IMA-ADPCM and PCM8) |
| STRM | 603 | voice clips (≤ 10 s), no music |

| Song | Plays in | Length | Loops |
|---|---|---|---|
| `BGM_001` | prologue (the only SSEQ in RAM while it runs) | 114.9 s, 45 bars, 94 BPM, 16 tracks | no |
| `BGM_002`, `BGM_015`–`BGM_021` | not identified | 31–122 s | no |
| the others | not identified | 51–118 s per pass | yes |

The original prologue (118.0 s of script) ends 3.1 s after `BGM_001`; the game was made to fit. A translated prologue
with longer durations ran on in silence (channels idle from ~115 s until the next scene starts its own song).

## SDAT layout (as used)

```
0x00  "SDAT", BOM, version, u32 file size, u16 header size, u16 blocks
0x10  u32 offset + u32 size of SYMB, INFO, FAT, FILE
SYMB / INFO: magic, size, 8 × u32 record offsets (relative to the block); record = u32 count + u32 entry offsets
      SEQ info entry: u16 file id, u16, u16 bank, u8 volume, u8 channel priority, u8 player priority, u8 player
FAT:  "FAT ", size, u32 count, 16-byte entries {u32 offset from the start of the SDAT, u32 size, 8 reserved}
FILE: "FILE", size, u32 count, 4 reserved, file data (32-byte aligned)
```

A replaced sequence is appended to the FILE block and only its FAT entry changes, so no other file moves.

## SSEQ (as used)

Header `SSEQ` (0x10 bytes), `DATA` block, u32 data offset at 0x18 (0x1C); offsets in commands are relative to it.
Track 0 starts with `FE` (u16 mask of used tracks) and `93 tt oo oo oo` per further track.

| Command | Meaning |
|---|---|
| `00`–`7F` key, u8 velocity, varlen duration | note; waits for its duration only when note-wait (`C7`) is on (the default) |
| `80` varlen, `81` varlen | rest (ticks), instrument |
| `94` / `95` u24 | jump / call, `FD` return, `D4` u8 count … `FC` loop (0 = endless), `FF` end |
| `C0`–`DF` u8 | pan, volume, master volume, transpose, pitch bend, bend range, priority, note-wait, tie, portamento, modulation, envelope (`D0`–`D3`), expression (`D5`) |
| `E0` / `E1` / `E3` s16 | modulation delay / tempo (BPM) / pitch sweep |
| `A0`–`A2`, `B0`–`BD` | random / variable / if prefixes, variable operations (not used by the game's songs) |

Timing: 48 ticks per quarter note; the driver runs every 64 × 2728 ARM7 cycles (~5.21 ms), adds the tempo to a
counter and plays a tick for every 240. `BGM_001`: tempo 94, bar of 192 ticks = 2.554 s.

## Repeating bars (confirmed in the emulator)

`Sequence` flattens every track (calls and counted loops expanded, rests become time), and writes it back linearly
(note-wait off, rests between the events). Rewriting without a change gives the same events (checked on `BGM_001`).
With a repeat of bars [from, to):

1. events before bar `to` stay; at bar `to` the last value of every state command before bar `from` (instrument,
   volume, pan, expression, tempo, envelope, …) is written, then the events of bars [from, to) again;
2. everything after is moved by the repeated length; notes ringing across the seam are kept;
3. the copy can be played several times (`Times`, e.g. one bar 8 more times), each copy starting with the restored state;
4. several repeats can be set; their bars refer to the original song and must not overlap. They are applied from the
   last to the first, so each one's bars are still where the original song has them;
5. a tag after the data remembers the repeats, so reading the file again gives the original song and its repeats
   (changing them never stretches twice): per repeat u16 from + u16 to + u16 times + u16 0, then u16 count + u16 0 and
   `RPT\0` as the last 4 bytes. Files of the first version end with 12 bytes `RPT\0` + from + to + times + 0 and are
   still read. The game ignores bytes after the end commands.

Songs that loop (backward jump, endless loop) or use random/variable commands are refused.

In the prologue editor each repeat is a row ("Repeat bars … to … n more times", "Add repeat", "Remove", with the time of
the bars in the song); the line above shows the music length and how long before the prologue it ends. The next scene
starts its own music about 3.5 s before the prologue script ends, so a song ending later loses its last notes.

Prologue of the test ROM (138.9 s): bars 33–40 (counted from 1) play twice, `BGM_001` lasts 135.3 s. Tested in BizHawk:
the song (40.5 KB instead of 29.9 KB) loads and plays to frame ~8940, the next scene starts its music at ~9060 as in
the original; before, the channels were silent from frame ~7860. Bar 13 (starts at 0:30.6) played 8 more times gives
the same length (135.3 s, 43.9 KB) and the same result in BizHawk.

## Open questions

- Which songs the epilogues, the staff roll and the menus play (the epilogue editor has no music section yet).
- How large the sound heap is; 40.5 KB works for `BGM_001`.
