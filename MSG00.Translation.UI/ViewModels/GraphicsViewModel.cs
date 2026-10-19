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
using MSG00.Translation.UI.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using ICommand = System.Windows.Input.ICommand;

namespace MSG00.Translation.UI.ViewModels
{
    /// <summary>
    /// Graphics of a NARC archive like 2D/Briefing.narc: backgrounds (NCLR + NCGR + NSCR) and sprite cells (NCER).
    /// Export as PNG, edit in an image editor, import (nearest colors of the original palette). See docs/graphics/README.md.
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

            var items = reader.ReadBackgrounds(narc).Select(x => new GraphicsItem(x)).ToList();
            foreach (var sprites in reader.ReadSprites(narc))
            {
                // animation frames often repeat a cell exactly; show each picture once, leave out empty cells
                var seen = new HashSet<string>();
                foreach (var cell in sprites.Cells)
                {
                    var pixels = SpriteImage.Render(sprites, cell).Pixels;
                    if (pixels.Where((_, i) => i % 4 == 3).Any(a => a != 0) && seen.Add(Convert.ToHexString(MD5.HashData(pixels))))
                    {
                        items.Add(new GraphicsItem(sprites, cell));
                    }
                }
            }

            Items = new ObservableCollection<GraphicsItem>(items);
        }

        /// <summary>selects the first item; creates the preview bitmap, so it is called on the UI thread after loading</summary>
        public void SelectFirst() => SelectedItem = Items.FirstOrDefault();

        public ObservableCollection<GraphicsItem> Items { get; }

        public bool HasNoItems => Items.Count == 0;

        private GraphicsItem? _selectedItem;
        public GraphicsItem? SelectedItem
        {
            get => _selectedItem;
            set
            {
                if (SetProperty(ref _selectedItem, value))
                {
                    UpdatePreview();
                }
            }
        }

        private Bitmap? _preview;
        public Bitmap? Preview
        {
            get => _preview;
            private set => SetProperty(ref _preview, value);
        }

        public string Info => SelectedItem?.Info ?? string.Empty;

        public override Task<bool> HasUnappliedChangesAsync() => Task.FromResult(!_narc.AsSpan().SequenceEqual(_applied));

        public ICommand ExportCommand => new AsyncRelayCommand(ExportAsync);

        public ICommand ImportCommand => new AsyncRelayCommand(ImportAsync);

        public ICommand SaveCommand => new AsyncRelayCommand(ApplyAsync);

        private void UpdatePreview()
        {
            Preview = SelectedItem is { } item ? PngImageFile.ToBitmap(item.Render()) : null;
            RaisePropertyChanged(nameof(Info));
        }

        private async Task ExportAsync()
        {
            if (SelectedItem is not { } item)
            {
                return;
            }

            await PngImageFile.ExportAsync(_storageProvider, $"{Path.GetFileNameWithoutExtension(_romPath)}__{item.FileLabel}.png", item.Render());
        }

        /// <summary>
        /// Replaces the selected background or sprite cell with the image; colors are matched to the palette.
        /// </summary>
        private async Task ImportAsync()
        {
            if (SelectedItem is not { } item || await PngImageFile.ImportAsync(_storageProvider) is not { } image)
            {
                return;
            }

            var newPalette = item.CanCreatePalette && await ConfirmAsync("Import", "Make a new palette from the image?\n\n"
                + "Yes: the 255 colors of the background are replaced by the best colors for this image (smooth gradients, new colors). "
                + "Other layers of the same screen (text, windows) may use colors of this palette and change color too, check the result in the game.\n\n"
                + "No: the image keeps the current palette (every pixel gets the nearest of its colors).");

            try
            {
                _narc = item.Import(image, _narc, _writer, newPalette);
                UpdatePreview();
            }
            catch (InvalidOperationException e)
            {
                await ShowMessageAsync("Import", e.Message);
            }
        }

        /// <summary>
        /// Writes the archive into the ROM kept in memory; "Save ROM as" writes the new .nds.
        /// </summary>
        private async Task ApplyAsync()
        {
            _romService.ReplaceFile(_romPath, _narc);
            _applied = _narc;
            await ShowMessageAsync("Applied", $"{_romPath} was updated in the opened ROM.\nUse \"Save ROM as\" to write a new .nds file.");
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

    /// <summary>a background or one sprite cell of the archive</summary>
    public sealed class GraphicsItem
    {
        private readonly Background? _background;
        private readonly SpriteSet? _sprites;
        private readonly SpriteCell? _cell;

        public GraphicsItem(Background background)
        {
            _background = background;
            Label = $"{background.Name.Split('/').Last()} (background)";
            FileLabel = background.Name.Split('/').Last();
        }

        public GraphicsItem(SpriteSet sprites, SpriteCell cell)
        {
            _sprites = sprites;
            _cell = cell;
            Label = $"{sprites.Name.Split('/').Last()} #{cell.Index}";
            FileLabel = $"{sprites.Name.Split('/').Last()}#{cell.Index}";
        }

        public string Label { get; }

        /// <summary>used in export file names: archive__name.png or archive__name#cell.png</summary>
        public string FileLabel { get; }

        public string Info => _background is { } background
            ? $"Background {background.Width} × {background.Height} px (the DS shows the top 192 rows), {background.BitsPerPixel}-bit colors, room for {background.TileCount} tiles"
            : $"Sprite cell {_cell!.Width} × {_cell.Height} px, {_cell.Oams.Count} parts. Other cells using the same tiles (animation frames, selected states) change too.";

        public RgbaImage Render() => _background != null ? BackgroundImage.Render(_background) : SpriteImage.Render(_sprites!, _cell!);

        /// <summary>8-bit backgrounds can get a new palette made from the imported image</summary>
        public bool CanCreatePalette => _background != null && BackgroundPalette.CanCreate(_background);

        /// <param name="newPalette">backgrounds: replace the palette with one made from the image (<see cref="BackgroundPalette"/>)</param>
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

            _sprites!.Tiles = SpriteImage.Import(_sprites, _cell!, image);
            return writer.Write(narc, _sprites);
        }

        public override string ToString() => Label;
    }
}