using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using MsBox.Avalonia;
using MsBox.Avalonia.Dto;
using MsBox.Avalonia.Enums;
using MSG00.Translation.Application.Features.Graphics;
using MSG00.Translation.Application.Features.Rom;
using MSG00.Translation.UI.Controls;
using MSG00.Translation.UI.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using ICommand = System.Windows.Input.ICommand;

namespace MSG00.Translation.UI.ViewModels
{
    /// <summary>
    /// Graphics of a NARC archive like 2D/Briefing.narc: backgrounds (NCLR + NCGR + NSCR) and sprite cells (NCER).
    /// Export as PNG, edit in an image editor, import (nearest colors of the original palette, or a new palette for 8-bit graphics). See docs/graphics/README.md.
    /// </summary>
    public class GraphicsViewModel : ViewModelBase
    {
        private readonly IWriter _writer;
        private readonly IRomService _romService;
        private readonly IStorageProvider _storageProvider;
        private readonly string _romPath;
        private byte[] _narc;

        /// <summary>the archive as last applied (or as opened); imports replace <see cref="_narc"/> with a new array</summary>
        private byte[] _applied;

        public GraphicsViewModel(byte[] narc, IReader reader, IWriter writer, IRomService romService, IStorageProvider storageProvider, string romPath)
        {
            _narc = narc;
            _applied = narc;
            _writer = writer;
            _romService = romService;
            _storageProvider = storageProvider;
            _romPath = romPath;

            var pictures = reader.ReadBackgrounds(narc).Select(x => new GraphicsItem(x)).ToList();
            var sharedTiles = new List<GraphicsItem>();
            foreach (var sprites in reader.ReadSprites(narc))
            {
                // animation frames often repeat a cell exactly; show each picture once, leave out empty cells
                // (cells of shared tiles only, e.g. a lone plate, are under "Shared tiles")
                var seen = new HashSet<string>();
                foreach (var item in sprites.Cells.Select(x => new GraphicsItem(sprites, x)))
                {
                    var pixels = item.Render().Pixels;
                    if (IsVisible(pixels) && seen.Add(Convert.ToHexString(MD5.HashData(pixels))))
                    {
                        pictures.Add(item);
                    }
                }

                sharedTiles.AddRange(SpritePart.Shared(sprites).Select(x => new GraphicsItem(sprites, x)).Where(x => IsVisible(x.Render().Pixels)));
            }

            Pictures = new ObservableCollection<GraphicsItem>(pictures);
            SharedTiles = new ObservableCollection<GraphicsItem>(sharedTiles);
            Items = [.. pictures, .. sharedTiles];
            foreach (var item in Items)
            {
                item.LabelsChanged += (_, _) =>
                {
                    if (item == SelectedItem)
                    {
                        UpdatePreview();
                    }
                };
            }
        }

        /// <summary>the archive name without folder and extension, e.g. "Briefing"</summary>
        private string Archive => Path.GetFileNameWithoutExtension(_romPath);

        private static bool IsVisible(byte[] pixels) => pixels.Where((_, i) => i % 4 == 3).Any(a => a != 0);

        /// <summary>selects the first item; creates the preview bitmap, so it is called on the UI thread after loading</summary>
        public void SelectFirst()
        {
            SelectedPicture = Pictures.FirstOrDefault();
            SelectedSharedTiles = SharedTiles.FirstOrDefault();
            SelectedItem = SelectedPicture ?? SelectedSharedTiles;
        }

        /// <summary>every item: <see cref="Pictures"/> and <see cref="SharedTiles"/></summary>
        public IReadOnlyList<GraphicsItem> Items { get; }

        /// <summary>backgrounds and sprite cells, sprite cells without the tiles they use several times</summary>
        public ObservableCollection<GraphicsItem> Pictures { get; }

        /// <summary>sprite tiles used several times in a cell (plates, frames, icons), hidden in the pictures; nothing to translate</summary>
        public ObservableCollection<GraphicsItem> SharedTiles { get; }

        public bool HasNoItems => Items.Count == 0;

        public bool HasSharedTiles => SharedTiles.Count > 0;

        private int _selectedTab;
        /// <summary>0: pictures, 1: shared tiles; the selected item is the one selected in that list</summary>
        public int SelectedTab
        {
            get => _selectedTab;
            set
            {
                if (SetProperty(ref _selectedTab, value))
                {
                    SelectedItem = value == 1 ? SelectedSharedTiles : SelectedPicture;
                }
            }
        }

        private GraphicsItem? _selectedPicture;
        public GraphicsItem? SelectedPicture
        {
            get => _selectedPicture;
            set
            {
                if (SetProperty(ref _selectedPicture, value) && value != null)
                {
                    SelectedItem = value;
                }
            }
        }

        private GraphicsItem? _selectedSharedTiles;
        public GraphicsItem? SelectedSharedTiles
        {
            get => _selectedSharedTiles;
            set
            {
                if (SetProperty(ref _selectedSharedTiles, value) && value != null)
                {
                    SelectedItem = value;
                }
            }
        }

        private GraphicsItem? _selectedItem;
        /// <summary>the item shown and edited: selected in the list of the open tab</summary>
        public GraphicsItem? SelectedItem
        {
            get => _selectedItem;
            private set
            {
                if (SetProperty(ref _selectedItem, value))
                {
                    SelectedLabel = null;
                    UpdatePreview();
                    RaisePropertyChanged(nameof(Labels));
                    RaisePropertyChanged(nameof(HasPreset));
                    RaisePropertyChanged(nameof(VisibleHeight));
                    RaisePropertyChanged(nameof(AllowShared));
                    RaisePropertyChanged(nameof(IsSprite));
                }
            }
        }

        public ObservableCollection<TextLabel>? Labels => SelectedItem?.Labels;

        private TextLabel? _selectedLabel;
        public TextLabel? SelectedLabel
        {
            get => _selectedLabel;
            set
            {
                if (SetProperty(ref _selectedLabel, value))
                {
                    IsPickingFill = false;
                    IsPickingText = false;
                }
            }
        }

        private bool _isPickingFill;
        /// <summary>the color picker tool is on: the next click on the picture sets the fill color of the selected label</summary>
        public bool IsPickingFill
        {
            get => _isPickingFill;
            set
            {
                if (SetProperty(ref _isPickingFill, value && SelectedLabel != null))
                {
                    if (_isPickingFill)
                    {
                        IsPickingText = false;
                    }

                    RaisePropertyChanged(nameof(IsPicking));
                }
            }
        }

        private bool _isPickingText;
        /// <summary>the reconstruct tool is on: the next click on the picture picks a color of the old text, whose pixels are then reconstructed</summary>
        public bool IsPickingText
        {
            get => _isPickingText;
            set
            {
                if (SetProperty(ref _isPickingText, value && SelectedLabel != null))
                {
                    if (_isPickingText)
                    {
                        IsPickingFill = false;
                    }

                    RaisePropertyChanged(nameof(IsPicking));
                }
            }
        }

        /// <summary>one of the picking tools is on (the preview picks a pixel instead of drawing)</summary>
        public bool IsPicking => IsPickingFill || IsPickingText;

        public IReadOnlyList<int> Zooms { get; } = [1, 2, 3, 4, 6, 8];

        private int _zoom = 3;
        public int Zoom
        {
            get => _zoom;
            set => SetProperty(ref _zoom, value);
        }

        private bool _showLabels = true;
        /// <summary>off: the item without its labels (to compare)</summary>
        public bool ShowLabels
        {
            get => _showLabels;
            set
            {
                if (SetProperty(ref _showLabels, value))
                {
                    UpdatePreview();
                }
            }
        }

        private string _pointerInfo = string.Empty;
        public string PointerInfo
        {
            get => _pointerInfo;
            set => SetProperty(ref _pointerInfo, value);
        }

        /// <summary>the DS shows the top 192 rows of a background</summary>
        public int VisibleHeight => SelectedItem?.IsBackground == true ? 192 : 0;

        public bool IsSprite => SelectedItem is { IsSpriteCell: true };

        public bool AllowShared
        {
            get => SelectedItem?.AllowShared ?? false;
            set
            {
                if (SelectedItem is { } item && item.AllowShared != value)
                {
                    item.AllowShared = value;
                    item.HasUnappliedLabels = item.Labels.Count > 0;
                    RaisePropertyChanged(nameof(AllowShared));
                    // the picture shows the shared tiles only while they may be changed
                    UpdatePreview();
                }
            }
        }

        /// <summary>the tool has an English layout for the selected item</summary>
        public bool HasPreset => SelectedItem is { } item && LabelLayouts.FindPreset(Archive, item.FileLabel) != null;

        private Bitmap? _preview;
        public Bitmap? Preview
        {
            get => _preview;
            private set => SetProperty(ref _preview, value);
        }

        public string Info => SelectedItem?.Info ?? string.Empty;

        public override Task<bool> HasUnappliedChangesAsync() =>
            Task.FromResult(!_narc.AsSpan().SequenceEqual(_applied) || Items.Any(x => x.HasUnappliedLabels));

        public ICommand ExportCommand => new AsyncRelayCommand(ExportAsync);

        public ICommand ImportCommand => new AsyncRelayCommand(ImportAsync);

        public ICommand SaveCommand => new AsyncRelayCommand(ApplyAsync);

        public ICommand DrawLabelCommand => new RelayCommand<PixelRect>(DrawLabel);

        public ICommand PickCommand => new RelayCommand<PixelPoint>(Pick);

        public ICommand NoFillCommand => new RelayCommand(NoFill);

        public ICommand CancelPickCommand => new RelayCommand(() =>
        {
            IsPickingFill = false;
            IsPickingText = false;
        });

        public ICommand DraggedCommand => new RelayCommand<LabelDrag>(Dragged);

        public ICommand UndoCommand => new RelayCommand(Undo);

        public ICommand RedoCommand => new RelayCommand(Redo);

        public ICommand AddLabelCommand => new RelayCommand(AddLabel);

        public ICommand DuplicateLabelCommand => new RelayCommand(DuplicateLabel);

        public ICommand RemoveLabelCommand => new RelayCommand(RemoveLabel);

        public ICommand LoadPresetCommand => new AsyncRelayCommand(LoadPresetAsync);


        private void UpdatePreview()
        {
            // without labels: the item as it is in the archive now (after "Apply to ROM": the result of the import)
            Preview = SelectedItem is { } item ? PngImageFile.ToBitmap(ShowLabels ? item.RenderWithLabels() : item.Render()) : null;
            RaisePropertyChanged(nameof(Info));
        }

        /// <summary>exports what the preview shows (with the labels unless they are hidden)</summary>
        private async Task ExportAsync()
        {
            if (SelectedItem is not { } item)
            {
                return;
            }

            await PngImageFile.ExportAsync(_storageProvider, $"{Archive}__{item.FileLabel}.png", ShowLabels ? item.RenderWithLabels() : item.Render());
        }

        /// <summary>a new label in the area drawn on the preview, with the style of the selected (or last) label</summary>
        private void DrawLabel(PixelRect area)
        {
            if (SelectedItem is not { } item)
            {
                return;
            }

            var label = (SelectedLabel ?? item.Labels.LastOrDefault())?.Copy() ?? new TextLabel { Size = 10, Color = "#FFFFFF" };
            label.X = area.X;
            label.Y = area.Y;
            label.W = area.Width;
            label.H = area.Height;
            label.TextX = null;
            label.Text = "TEXT";
            item.Labels.Add(label);
            SelectedLabel = label;
            Remember(item, new LabelEdit(label, default, area, item.Labels.Count - 1));
        }

        /// <summary>a label was moved or resized with the mouse</summary>
        private void Dragged(LabelDrag? drag)
        {
            if (SelectedItem is { } item && drag != null)
            {
                Remember(item, new LabelEdit(drag.Label, drag.Before, Area(drag.Label)));
            }
        }

        private static void Remember(GraphicsItem item, LabelEdit edit)
        {
            item.UndoEdits.Push(edit);
            item.RedoEdits.Clear();
        }

        /// <summary>Ctrl+Z: takes back the last move, resize or drawn label (edits of labels removed since are skipped)</summary>
        private void Undo()
        {
            if (SelectedItem is not { } item || Next(item.UndoEdits, item) is not { } edit)
            {
                return;
            }

            if (edit.AddedAt is not null)
            {
                item.Labels.Remove(edit.Label);
                SelectedLabel = null;
            }
            else
            {
                SetArea(edit.Label, edit.Before);
                SelectedLabel = edit.Label;
            }

            item.RedoEdits.Push(edit);
        }

        /// <summary>Ctrl+Y / Ctrl+Shift+Z: does an undone edit again</summary>
        private void Redo()
        {
            if (SelectedItem is not { } item || item.RedoEdits.Count == 0)
            {
                return;
            }

            var edit = item.RedoEdits.Pop();
            if (edit.AddedAt is { } index)
            {
                item.Labels.Insert(Math.Min(index, item.Labels.Count), edit.Label);
            }
            else if (item.Labels.Contains(edit.Label))
            {
                SetArea(edit.Label, edit.After);
            }
            else
            {
                return;
            }

            SelectedLabel = edit.Label;
            item.UndoEdits.Push(edit);
        }

        /// <summary>the most recent edit whose label still exists (a drawn label is undone by removing it, so it must exist too)</summary>
        private static LabelEdit? Next(Stack<LabelEdit> edits, GraphicsItem item)
        {
            while (edits.TryPop(out var edit))
            {
                if (item.Labels.Contains(edit.Label))
                {
                    return edit;
                }
            }

            return null;
        }

        private static PixelRect Area(TextLabel label) => new(label.X, label.Y, label.W, label.H);

        private static void SetArea(TextLabel label, PixelRect area)
        {
            label.X = area.X;
            label.Y = area.Y;
            label.W = area.Width;
            label.H = area.Height;
        }

        private void AddLabel() => DrawLabel(new PixelRect(8, 8, 64, 13));

        /// <summary>a copy of the selected label right below it</summary>
        private void DuplicateLabel()
        {
            if (SelectedItem is not { } item || SelectedLabel is not { } selected)
            {
                return;
            }

            var label = selected.Copy();
            label.Y += label.H;
            item.Labels.Insert(item.Labels.IndexOf(selected) + 1, label);
            SelectedLabel = label;
        }

        private void RemoveLabel()
        {
            if (SelectedItem is not { } item || SelectedLabel is not { } selected)
            {
                return;
            }

            var index = item.Labels.IndexOf(selected);
            item.Labels.Remove(selected);
            SelectedLabel = item.Labels.Count > 0 ? item.Labels[Math.Min(index, item.Labels.Count - 1)] : null;
        }

        /// <summary>
        /// color picker (or Ctrl+click): the selected label fills its area with the color of the clicked pixel;
        /// reconstruct tool: the clicked color is a color of the old text, whose pixels are recalculated from the surroundings
        /// </summary>
        private void Pick(PixelPoint pixel)
        {
            var reconstruct = IsPickingText;
            IsPickingFill = false;
            IsPickingText = false;
            if (SelectedItem is not { } item || SelectedLabel is not { } label)
            {
                return;
            }

            var image = item.LabelBase ?? item.Render();
            var p = (pixel.Y * image.Width + pixel.X) * 4;
            var color = $"#{image.Pixels[p]:X2}{image.Pixels[p + 1]:X2}{image.Pixels[p + 2]:X2}";
            if (reconstruct)
            {
                label.AddReconstructColor(color);
            }
            else
            {
                label.Fill = $"color:{color}";
            }
        }

        private void NoFill()
        {
            if (SelectedLabel is { } label)
            {
                label.Fill = "none";
            }
        }

        private async Task LoadPresetAsync()
        {
            if (SelectedItem is not { } item || LabelLayouts.FindPreset(Archive, item.FileLabel) is not { } preset)
            {
                return;
            }

            if (item.Labels.Count > 0 && !await ConfirmAsync("Auto", "Replace the labels of this item with the label boxes shipped with the tool (placeholder texts)?"))
            {
                return;
            }

            item.SetLabels(preset.Labels, preset.AllowShared);
            SelectedLabel = null;
            RaisePropertyChanged(nameof(AllowShared));
        }

        /// <summary>paints the labels onto the item and imports the result, like an edited PNG</summary>
        /// <returns>false when the image was refused; notes about sprite pixels that are not as painted</returns>
        private async Task<(bool Applied, List<string> Notes)> ApplyLabelsAsync(GraphicsItem item)
        {
            var (image, reverted, notAsPainted) = item.LabelImageToImport();
            return await ImportImageAsync(item, image, $"Apply to ROM: {item.Label}", askOnlyWhenNeeded: true)
                ? (true, SharedTileNotes(item, reverted, notAsPainted))
                : (false, []);
        }

        /// <summary>notes about changed sprite pixels on tiles used more than once in the cell (see <see cref="GraphicsItem.ImageToImport"/>)</summary>
        private static List<string> SharedTileNotes(GraphicsItem item, int reverted, int notAsPainted)
        {
            var notes = new List<string>();
            if (reverted > 0)
            {
                notes.Add($"{item.Label}: {reverted} changed pixels lie outside the cell's own parts, on sprite tiles that are used more than once in this cell (plates, frames), and were left as they were, "
                    + "otherwise the change would show on every copy. Keep the text inside the area of the old text, or tick \"Show and change shared tiles\" when the other copies are hidden.");
            }

            if (notAsPainted > 0)
            {
                notes.Add($"{item.Label}: {notAsPainted} pixels made transparent still show the plate behind them: its tiles are used more than once in this cell and are not cleared.");
            }

            return notes;
        }

        /// <summary>
        /// Replaces the selected background or sprite cell with the image; colors are matched to the palette. Sprite
        /// pixels on tiles used more than once in the cell are set back like for labels (unless "Show and change shared tiles").
        /// </summary>
        private async Task ImportAsync()
        {
            if (SelectedItem is not { } item || await PngImageFile.ImportAsync(_storageProvider) is not { } png)
            {
                return;
            }

            var (image, reverted, notAsPainted) = item.ImageToImport(png);
            if (!await ImportImageAsync(item, image, "Import"))
            {
                return;
            }

            if (item.LabelBase != null)
            {
                // labels are painted on the imported image from now on (e.g. a background cleaned in an image editor)
                item.ResetLabelBase();
                item.HasUnappliedLabels = item.Labels.Count > 0;
                UpdatePreview();
            }

            if (SharedTileNotes(item, reverted, notAsPainted) is { Count: > 0 } notes)
            {
                await ShowMessageAsync("Import", string.Join("\n\n", notes));
            }
        }

        /// <param name="askOnlyWhenNeeded">labels: ask for a new palette only when the picture has colors the palette lacks</param>
        /// <returns>false when the image was refused</returns>
        private async Task<bool> ImportImageAsync(GraphicsItem item, RgbaImage image, string title, bool askOnlyWhenNeeded = false)
        {
            var newPalette = item.CanCreatePalette && !(askOnlyWhenNeeded && item.FitsPalette(image)) && await ConfirmAsync(title, "Make a new palette from the image?\n\n" + item.NewPaletteInfo + "\n\n"
                + "No: the image keeps the current palette (every pixel gets the nearest of its colors).");

            try
            {
                _narc = item.Import(image, _narc, _writer, newPalette);
                item.HasUnappliedLabels = false;
                UpdatePreview();
                return true;
            }
            catch (InvalidOperationException e)
            {
                await ShowMessageAsync(title, e.Message);
                return false;
            }
        }

        /// <summary>
        /// Paints the changed labels of all items into the archive, then writes the archive into the ROM kept in
        /// memory; "Save ROM as" writes the new .nds.
        /// </summary>
        private async Task ApplyAsync()
        {
            var notes = new List<string>();
            var refused = new List<string>();
            foreach (var item in Items.Where(x => x.HasUnappliedLabels && x.Labels.Count > 0).ToList())
            {
                var (applied, itemNotes) = await ApplyLabelsAsync(item);
                notes.AddRange(itemNotes);
                if (!applied)
                {
                    refused.Add(item.Label);
                }
            }

            _romService.ReplaceFile(_romPath, _narc);
            _applied = _narc;
            var message = $"{_romPath} was updated in the opened ROM.\nUse \"Save ROM as\" to write a new .nds file.";
            if (refused.Count > 0)
            {
                message += $"\n\nThe labels of {string.Join(", ", refused)} could not be applied.";
            }

            if (notes.Count > 0)
            {
                message += "\n\n" + string.Join("\n\n", notes) + "\n\nUntick \"Show labels\" to see the picture as it is now in the archive.";
            }

            await ShowMessageAsync("Applied", message);
        }

        private static async Task ShowMessageAsync(string title, string message)
        {
            await MessageBoxManager.GetMessageBoxStandard(new MessageBoxStandardParams
            {
                ContentTitle = title,
                ContentMessage = message,
                ButtonDefinitions = ButtonEnum.Ok,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            }).ShowAsync();
        }

        /// <summary>modal over the main window</summary>
        private static async Task<bool> ConfirmAsync(string title, string message)
        {
            var box = MessageBoxManager.GetMessageBoxStandard(new MessageBoxStandardParams
            {
                ContentTitle = title,
                ContentMessage = message,
                ButtonDefinitions = ButtonEnum.YesNo,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            });
            var result = Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner }
                ? await box.ShowWindowDialogAsync(owner)
                : await box.ShowAsync();

            return result == ButtonResult.Yes;
        }
    }

    /// <summary>a label moved or resized with the mouse (area before and after), or drawn (<paramref name="AddedAt"/> = its index)</summary>
    public sealed record LabelEdit(TextLabel Label, PixelRect Before, PixelRect After, int? AddedAt = null);

    /// <summary>a background, one sprite cell of the archive, or a block of sprite tiles used several times in a cell</summary>
    public sealed class GraphicsItem
    {
        private readonly Background? _background;
        private readonly SpriteSet? _sprites;
        private readonly SpriteCell? _cell;

        /// <summary>the cell without the OAMs whose tiles it uses several times (plates, frames), see <see cref="SpriteImage.WithoutSharedTiles"/></summary>
        private readonly SpriteCell? _ownCell;

        private readonly SpritePart? _part;

        /// <summary>the image the labels are painted on, without and with the shared tiles of the cell</summary>
        private (RgbaImage Own, RgbaImage All)? _labelBase;

        /// <summary>the text labels painted onto the item (<see cref="LabelPainter"/>)</summary>
        public ObservableCollection<TextLabel> Labels { get; } = new();

        /// <summary>
        /// sprite cells: show the tiles used more than once in the cell (plates, frames) and keep changes on them (see
        /// <see cref="SpriteImage.RevertSharedTiles"/>); otherwise they are hidden and edited as items of their own
        /// </summary>
        public bool AllowShared { get; set; }

        /// <summary>the image the labels are painted on: the item as it was when the first label was added (or after the last PNG import)</summary>
        public RgbaImage? LabelBase => _labelBase is { } images ? AllowShared ? images.All : images.Own : null;

        /// <summary>keeps the item as it is now as the image the labels are painted on, unless there is one already</summary>
        public void KeepLabelBase() => _labelBase ??= Renders();

        /// <summary>the item as it is now becomes the image the labels are painted on (after an import)</summary>
        public void ResetLabelBase() => _labelBase = Renders();

        private (RgbaImage Own, RgbaImage All) Renders() => _cell != null
            ? (SpriteImage.Render(_sprites!, _ownCell!), SpriteImage.Render(_sprites!, _cell))
            : (Render(), Render());

        /// <summary>the cell as the picture shows it</summary>
        private SpriteCell? Cell => AllowShared ? _cell : _ownCell;

        /// <summary>labels changed since they were last applied to the archive</summary>
        public bool HasUnappliedLabels { get; set; }

        /// <summary>mouse edits of the labels (move, resize, draw) for Ctrl+Z, most recent on top</summary>
        public Stack<LabelEdit> UndoEdits { get; } = new();

        /// <summary>undone mouse edits for Ctrl+Y</summary>
        public Stack<LabelEdit> RedoEdits { get; } = new();

        /// <summary>a label was added, removed or changed</summary>
        public event EventHandler? LabelsChanged;

        public bool IsBackground => _background != null;

        /// <summary>a sprite cell (not a background or a block of shared tiles)</summary>
        public bool IsSpriteCell => _cell != null;

        /// <summary>the item with its labels painted on</summary>
        public RgbaImage RenderWithLabels()
        {
            var image = LabelBase ?? Render();
            return Labels.Count > 0 ? LabelPainter.Paint(image, Labels) : image;
        }

        /// <summary>the painted image to import, see <see cref="ImageToImport"/></summary>
        public (RgbaImage Image, int Reverted, int NotAsPainted) LabelImageToImport() => ImageToImport(RenderWithLabels());

        /// <summary>
        /// The image (painted or a PNG) to import: for sprite cells, pixels that would land on tiles used more than
        /// once in the cell are set back unless <see cref="AllowShared"/>.
        /// </summary>
        /// <returns>also how many pixels were set back, and how many stay visible or hidden other than painted
        /// (a cleared pixel over plate tiles used more than once in the cell is not cleared)</returns>
        public (RgbaImage Image, int Reverted, int NotAsPainted) ImageToImport(RgbaImage image)
        {
            if (Cell is not { } cell)
            {
                return (image, 0, 0);
            }

            var (result, reverted) = AllowShared ? (image, 0) : SpriteImage.RevertSharedTiles(cell, Render(), image);
            return (result, reverted, SpriteImage.VisibilityDifferences(result, SpriteImage.RenderImported(_sprites!, cell, result)));
        }

        public void SetLabels(IEnumerable<TextLabel> labels, bool allowShared)
        {
            KeepLabelBase();
            AllowShared = allowShared;
            // one by one (not Clear) so the removed labels are unsubscribed
            while (Labels.Count > 0)
            {
                Labels.RemoveAt(Labels.Count - 1);
            }

            foreach (var label in labels)
            {
                Labels.Add(label);
            }
        }

        private void OnLabelsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            foreach (var label in e.OldItems?.OfType<TextLabel>() ?? [])
            {
                label.PropertyChanged -= OnLabelChanged;
            }

            foreach (var label in e.NewItems?.OfType<TextLabel>() ?? [])
            {
                label.PropertyChanged += OnLabelChanged;
            }

            OnLabelChanged(sender, EventArgs.Empty);
        }

        private void OnLabelChanged(object? sender, EventArgs e)
        {
            KeepLabelBase();
            HasUnappliedLabels = true;
            LabelsChanged?.Invoke(this, EventArgs.Empty);
        }

        public GraphicsItem(Background background)
        {
            _background = background;
            Labels.CollectionChanged += OnLabelsChanged;
            Label = $"{background.Name.Split('/').Last()} (background)";
            FileLabel = background.Name.Split('/').Last();
        }

        public GraphicsItem(SpriteSet sprites, SpriteCell cell)
        {
            _sprites = sprites;
            _cell = cell;
            _ownCell = SpriteImage.WithoutSharedTiles(cell);
            Labels.CollectionChanged += OnLabelsChanged;
            Label = $"{sprites.Name.Split('/').Last()} #{cell.Index}";
            FileLabel = $"{sprites.Name.Split('/').Last()}#{cell.Index}";
        }

        public GraphicsItem(SpriteSet sprites, SpritePart part)
        {
            _sprites = sprites;
            _part = part;
            Labels.CollectionChanged += OnLabelsChanged;
            Label = $"{sprites.Name.Split('/').Last()} tiles {part.TileOffset} ({part.Width}×{part.Height}, {part.Uses}×)";
            FileLabel = Path.GetFileNameWithoutExtension(part.FileName(sprites.Name.Split('/').Last()));
        }

        public string Label { get; }

        /// <summary>used in export file names: archive__name.png or archive__name#cell.png</summary>
        public string FileLabel { get; }

        public string Info => _background is { } background
            ? $"Background {background.Width} × {background.Height} px (the DS shows the top 192 rows), {background.BitsPerPixel}-bit colors, room for {background.TileCount} tiles"
            : _part is { } part
                ? $"Tiles {part.Width} × {part.Height} px at byte {part.TileOffset} of {_sprites!.Name.Split('/').Last()}, shown with palette {part.Palette}. "
                  + $"They are shown {part.Uses}× in the cells (plates, frames, icons), a change shows at every place. Nothing to translate here unless text is drawn into these tiles."
                : $"Sprite cell {_cell!.Width} × {_cell.Height} px, {_cell.Oams.Count} parts. Other cells using the same tiles (animation frames, selected states) change too."
                  + (_ownCell!.Oams.Count < _cell.Oams.Count && !AllowShared
                      ? $" {_cell.Oams.Count - _ownCell.Oams.Count} parts with tiles used several times in the cell (plates, frames) are hidden, they are under \"Shared tiles\"."
                      : string.Empty);

        public RgbaImage Render() => _background != null ? BackgroundImage.Render(_background)
            : _part != null ? _part.Render(_sprites!)
            : SpriteImage.Render(_sprites!, Cell!);

        /// <summary>every visible pixel of the image has a color of the palette (in DS colors, 5 bits per channel): a new palette is not needed</summary>
        public bool FitsPalette(RgbaImage image)
        {
            static int Ds(byte r, byte g, byte b) => (r >> 3) << 10 | (g >> 3) << 5 | b >> 3;
            var palette = (_background?.Colors ?? _sprites!.Colors).Select(c => Ds(c.R, c.G, c.B)).ToHashSet();
            for (var p = 0; p < image.Pixels.Length; p += 4)
            {
                if (image.Pixels[p + 3] >= 128 && !palette.Contains(Ds(image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2])))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>8-bit backgrounds and 8-bit sprites with a palette of their own can get a new palette made from the imported image</summary>
        public bool CanCreatePalette => _background != null ? BackgroundPalette.CanCreate(_background) : _part == null && SpritePalette.CanCreate(_sprites!, Cell!);

        /// <summary>what "Yes" does, for the question before the import</summary>
        public string NewPaletteInfo => _background != null
            ? $"Yes: colors 1–{BackgroundImage.OwnColors(_background)[0] - 1} of the background are replaced by the best colors for this image (smooth gradients, new colors). "
              + KeptColors(BackgroundImage.OwnColors(_background)[0], _background.Colors.Count)
              + "Other layers of the same screen (text, windows) may still use colors of this palette, check the result in the game."
            : $"Yes: the colors of {_sprites!.Name.Split('/').Last()} are replaced by the best colors for this image together with "
              + "all other cells of it (animation frames); the other cells keep their look as well as the new colors allow. "
              + "Other sprites of the same screen may use colors of this palette and change color too, check the result in the game.";

        /// <summary>the colors after the last one the picture shows belong to other layers (e.g. the font colors 253–255)</summary>
        private static string KeptColors(int own, int count) => own < count
            ? $"Colors {own}–{count - 1} are not shown by the background (the game keeps them for text and other layers), they stay. "
            : string.Empty;

        /// <param name="newPalette">replace the palette with one made from the image (<see cref="BackgroundPalette"/>, <see cref="SpritePalette"/>)</param>
        /// <returns>the archive with the imported image</returns>
        public byte[] Import(RgbaImage image, byte[] narc, IWriter writer, bool newPalette = false)
        {
            if (_background != null)
            {
                var colors = _background.Colors;
                if (newPalette)
                {
                    _background.Colors = BackgroundPalette.Create(_background, image);
                }

                try
                {
                    var (tiles, map) = BackgroundImage.Import(_background, image);
                    _background.Tiles = tiles;
                    _background.Map = map;
                }
                catch
                {
                    _background.Colors = colors;
                    throw;
                }

                return writer.Write(narc, _background);
            }

            if (_part != null)
            {
                _sprites!.Tiles = _part.Import(_sprites, image);
            }
            else if (newPalette)
            {
                (_sprites!.Colors, _sprites.Tiles) = SpritePalette.Import(_sprites, Cell!, image);
            }
            else
            {
                _sprites!.Tiles = SpriteImage.Import(_sprites, Cell!, image);
            }

            return writer.Write(narc, _sprites);
        }

        public override string ToString() => Label;
    }
}