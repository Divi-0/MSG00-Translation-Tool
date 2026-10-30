using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using MsBox.Avalonia;
using MsBox.Avalonia.Dto;
using MsBox.Avalonia.Enums;
using MSG00.Translation.Application.Features.Csvb.Mapi.PrologueEpilogue;
using MSG00.Translation.Application.Features.Csvb;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Threading.Tasks;
using System.Windows.Input;
using MSG00.Translation.Application.Features.Rom;
using MSG00.Translation.Application.Features.Sound;
using MSG00.Translation.UI.Models;

namespace MSG00.Translation.UI.ViewModels
{
    public class PrologueCsvbViewModel : CsvbViewModelBase, ITextSearchable
    {
        /// <summary>the prologue plays this sequence of Snd/sound_data.sdat (found in RAM while the prologue runs)</summary>
        public const string PrologueMusic = "BGM_001";

        private const string ProloguePath = "2D/Prologue.csvb";

        /// <summary>the original prologue (118.0 s) ends this long after its music (114.9 s)</summary>
        public const double MusicEndsBeforePrologueSeconds = 3.1;

        private readonly IWriter _writer;
        private readonly IRomService _romService;
        private readonly IMusicService _musicService;
        private readonly string _romPath;
        private readonly Sequence? _music;
        private readonly string _musicError = string.Empty;
        private bool _isMusicChanged;

        public PrologueCsvbViewModel(PrologueCsvb csvbFile, IStorageProvider storageProvider, IWriter writer, IRomService romService, IMusicService musicService, string romPath) : base(storageProvider)
        {
            _writer = writer;
            _romService = romService;
            _musicService = musicService;
            _romPath = romPath;
            PrologueFile = csvbFile;
            IsFileLoaded = true;

            // epilogues share this editor; which songs they play is not known yet
            if (romPath == ProloguePath)
            {
                try
                {
                    _music = musicService.ReadSequence(PrologueMusic);
                    foreach (var repeat in _music.Repeats.OrderBy(x => x.FromBar))
                    {
                        AddRepeatRow(repeat);
                    }
                }
                catch (Exception e) when (e is NotSupportedException or InvalidDataException or FileNotFoundException)
                {
                    _musicError = $"The music ({PrologueMusic}) can not be lengthened: {e.Message}";
                }
            }
        }

        public string RomPath => _romPath;

        public bool HasMusicSection => _romPath == ProloguePath;

        public bool CanEditMusic => _music != null;

        /// <summary>frames of the whole script: every image plus every fade</summary>
        public int PrologueFrames => (int)PrologueFile!.ProEpiloguePointers.Sum(x => x.Type switch
        {
            ProloguePointerType.ShowImage => x.OffsetValue,
            ProloguePointerType.TransitionBefore or ProloguePointerType.TransitionAfter => x.OffsetValue >> 32,
            _ => 0,
        });

        public double PrologueSeconds => PrologueFrames / PrologueTextEntry.FramesPerSecond;

        public string MusicText
        {
            get
            {
                if (_music == null)
                {
                    return _musicError;
                }

                var music = _music.Seconds();
                var repeats = _music.Repeats.Count switch
                {
                    0 => string.Empty,
                    1 => " with 1 repeat",
                    var count => $" with {count} repeats",
                };
                var gap = PrologueSeconds - music;
                var end = gap >= 0 ? $"ends {gap:0.0} s before the prologue" : $"runs {-gap:0.0} s past the end of the prologue (cut off by the next scene)";
                return $"Music {PrologueMusic}: {Minutes(music)}{repeats} · prologue {Minutes(PrologueSeconds)} · the music {end}. "
                    + $"The original music ends {MusicEndsBeforePrologueSeconds:0.0} s before its prologue; the next scene starts its music about 3.5 s before the prologue ends.";
            }
        }

        /// <summary>"repeat bars … to … n more times" rows; bars refer to the original song and must not overlap</summary>
        public ObservableCollection<BarRepeatRow> RepeatRows { get; } = new();

        private string _repeatWarning = string.Empty;
        public string RepeatWarning
        {
            get => _repeatWarning;
            private set
            {
                SetProperty(ref _repeatWarning, value);
                RaisePropertyChanged(nameof(HasRepeatWarning));
            }
        }

        public bool HasRepeatWarning => RepeatWarning.Length > 0;

        /// <summary>adds an empty row; it takes effect once both bars are set</summary>
        public ICommand AddRepeatCommand => new RelayCommand(() =>
        {
            if (_music != null)
            {
                AddRepeatRow(null);
                UpdateRepeats();
            }
        });

        private void AddRepeatRow(BarRepeat? repeat)
        {
            var row = new BarRepeatRow(_music!, repeat, RemoveRepeatRow);
            row.Changed += (_, _) => UpdateRepeats();
            RepeatRows.Add(row);
        }

        private void RemoveRepeatRow(BarRepeatRow row)
        {
            RepeatRows.Remove(row);
            UpdateRepeats();
        }

        /// <summary>applies the complete rows to the song; nothing changes while the rows conflict</summary>
        private void UpdateRepeats()
        {
            if (_music == null)
            {
                return;
            }

            var repeats = RepeatRows.Select(x => x.Repeat).OfType<BarRepeat>().ToList();
            var problem = _music.CheckRepeats(repeats);
            RepeatWarning = problem != null
                ? $"Not applied: {problem}."
                : RepeatRows.Any(x => x.Repeat == null) ? "Rows without both bars are ignored." : string.Empty;

            if (problem == null && !_music.Repeats.SequenceEqual(repeats))
            {
                _music.Repeats = repeats;
                _isMusicChanged = true;
            }

            RaisePropertyChanged(nameof(MusicText));
        }

        private static string Minutes(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.f");

        /// <summary>
        /// Writes the csvb (and the fitted music) into the ROM kept in memory; "Save ROM as" writes the new .nds.
        /// </summary>
        protected override async Task SaveAsync()
        {
            var bytes = await WriteAsync();
            _romService.ReplaceFile(_romPath, bytes);
            _applied = bytes;

            var music = string.Empty;
            if (_music != null && _isMusicChanged)
            {
                _musicService.ReplaceSequence(PrologueMusic, _music);
                _isMusicChanged = false;
                music = $"\nThe music {PrologueMusic} was updated as well ({RomPaths.SoundArchive}).";
            }

            await MessageBoxManager.GetMessageBoxStandard(new MessageBoxStandardParams
            {
                ContentTitle = "Applied",
                ContentMessage = $"{_romPath} was updated in the opened ROM.{music}\nUse \"Save ROM as\" to write a new .nds file.",
                ButtonDefinitions = ButtonEnum.Ok,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            }).ShowAsync();
        }
        
        /// <summary>the file as last applied (or as opened), compared with the file written now</summary>
        private byte[] _applied = [];

        public override async Task InitializeAsync() => _applied = await WriteAsync();

        public override async Task<bool> HasUnappliedChangesAsync() => _isMusicChanged || !(await WriteAsync()).AsSpan().SequenceEqual(_applied);

        private async Task<byte[]> WriteAsync()
        {
            using var stream = new MemoryStream();
            await _writer.WriteFileAsync(stream, PrologueFile!);
            return stream.ToArray();
        }

        private async Task ExportAsync()
        {
            var selectedFile = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Select where to save file",
                SuggestedFileType = new FilePickerFileType("json")
                {
                    Patterns = new List<string>()
                    {
                        "*.json"
                    }
                },
                SuggestedFileName = "csvb.json"
            });

            if (selectedFile == null)
            {
                return;
            }
        
            var json = JsonSerializer.Serialize(TextPointers, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
            });
        
            await using var fileStream = await selectedFile.OpenWriteAsync().ConfigureAwait(false);
            await using var streamWriter = new StreamWriter(fileStream);
            await streamWriter.WriteAsync(json);
        }
        
        public new ICommand ExportCommand => new AsyncRelayCommand(ExportAsync);
        
        private async Task ImportAsync()
        {
            var selectFileList = await StorageProvider.OpenFilePickerAsync(
                new FilePickerOpenOptions
                {
                    AllowMultiple = false,
                    Title = "Select a json file to import",
                    FileTypeFilter = new List<FilePickerFileType>()
                    {
                        new FilePickerFileType("json")
                        {
                            Patterns = new List<string>()
                            {
                                "*.json"
                            }
                        }
                    }
                }).ConfigureAwait(false);

            if (!selectFileList.Any())
            {
                return;
            }

            await using var fileStream = await selectFileList[0].OpenReadAsync().ConfigureAwait(false);
            var importedTexts = JsonSerializer.Deserialize<ProloguePointerText[]>(fileStream);

            // foreach (var text in importedTexts!)
            // {
            //     var validationResult = await new TextHolderValidator().ValidateAsync(text);
            //
            //     if (!validationResult.IsValid)
            //     {
            //         Dispatcher.UIThread.Post(async void () =>
            //         {
            //             var dialog = MessageBoxManager.GetMessageBoxStandard(new MessageBoxStandardParams
            //             {
            //                 ContentTitle = "Error",
            //                 ContentMessage = JsonSerializer.Serialize(validationResult.Errors),
            //                 ButtonDefinitions = ButtonEnum.Ok,
            //                 WindowStartupLocation = WindowStartupLocation.CenterOwner
            //             });
            //
            //             await dialog.ShowAsync().ConfigureAwait(false);
            //         });
            //     }
            // }
        
            // apply the imported texts in order onto the loaded pointers, so the entries and durations stay attached
            foreach (var (entry, imported) in Entries.Zip(importedTexts!))
            {
                entry.Text = imported.TextLines;
            }
        }
        
        public new ICommand ImportCommand => new AsyncRelayCommand(ImportAsync);
        
        private PrologueCsvb? _prologueFile;
        public PrologueCsvb? PrologueFile
        {
            get => _prologueFile;
            set
            {
                SetProperty(ref _prologueFile, value);
                TextPointers = new ObservableCollection<ProloguePointerText>(_prologueFile!.ProEpiloguePointers.Where(x => x.Type == ProloguePointerType.Text).Cast<ProloguePointerText>().ToList());
                Entries = new ObservableCollection<PrologueTextEntry>(PrologueTextEntry.CreateEntries(_prologueFile.ProEpiloguePointers));

                // the prologue length follows the frames edited in the entries
                foreach (var entry in Entries)
                {
                    entry.PropertyChanged += (_, e) =>
                    {
                        if (e.PropertyName == nameof(PrologueTextEntry.Duration))
                        {
                            RaisePropertyChanged(nameof(PrologueFrames));
                            RaisePropertyChanged(nameof(PrologueSeconds));
                            RaisePropertyChanged(nameof(MusicText));
                        }
                    };
                }
            }
        }

        private ObservableCollection<PrologueTextEntry> _entries = new();
        public ObservableCollection<PrologueTextEntry> Entries
        {
            get => _entries;
            set => SetProperty(ref _entries, value);
        }

        public IEnumerable<SearchableText> SearchableTexts => Entries.Select((x, index) => new SearchableText(x, $"Text {index + 1}", x.Text, string.Empty));

        private ObservableCollection<ProloguePointerText> _textPointer = new();
        public ObservableCollection<ProloguePointerText> TextPointers
        {
            get => _textPointer;
            set => SetProperty(ref _textPointer, value);
        }

        private bool _isReadingFile;
        public bool IsReadingFile
        {
            get => _isReadingFile;
            set => SetProperty(ref _isReadingFile, value);
        }

        private bool _isFileLoaded;
        public bool IsFileLoaded
        {
            get => _isFileLoaded;
            set => SetProperty(ref _isFileLoaded, value);
        }

        private bool _isSaving;
        public bool IsSaving
        {
            get => _isSaving;
            set => SetProperty(ref _isSaving, value);
        }
    }
}
