using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using MSG00.Translation.UI.Services;
using MSG00.Translation.UI.ViewModels;

namespace MSG00.Translation.UI.Views
{
    public partial class CsvbSelectView : UserControl
    {
        /// <summary>the editor page slides in, its rows exist only after it is laid out</summary>
        private static readonly TimeSpan RevealRetryDelay = TimeSpan.FromMilliseconds(50);

        private const int RevealAttempts = 40;

        private CsvbSelectViewModel? _viewModel;

        public CsvbSelectView()
        {
            InitializeComponent();
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (_viewModel != null)
            {
                _viewModel.RevealTextRequested -= RevealText;
            }

            _viewModel = DataContext as CsvbSelectViewModel;
            if (_viewModel != null)
            {
                _viewModel.RevealTextRequested += RevealText;
            }
        }

        /// <summary>scrolls the editor to the row of a search result and selects the query in its text box</summary>
        private async void RevealText(TextReveal reveal)
        {
            for (var attempt = 0; attempt < RevealAttempts; attempt++)
            {
                if (FindContainer(reveal.Row) is { } container)
                {
                    container.BringIntoView();
                    SelectQuery(container, reveal.Query);
                    return;
                }

                await Task.Delay(RevealRetryDelay);
            }
        }

        private Control? FindContainer(object row) => Editor.GetVisualDescendants()
            .OfType<ItemsControl>()
            .Select(x => x.ContainerFromItem(row))
            .FirstOrDefault(x => x != null);

        /// <summary>the text box holding the query (rows can have other boxes, e.g. frames), otherwise the first one</summary>
        private static void SelectQuery(Control container, string query)
        {
            var textBoxes = container.GetVisualDescendants().OfType<TextBox>().ToList();
            foreach (var textBox in textBoxes)
            {
                var start = TextSearch.IndexOf(textBox.Text ?? string.Empty, query, out var length);
                if (start >= 0)
                {
                    textBox.Focus();
                    textBox.SelectionStart = start;
                    textBox.SelectionEnd = start + length;
                    return;
                }
            }

            textBoxes.FirstOrDefault()?.Focus();
        }
    }

    public class PreviewCsvbSelectViewModel : ViewModelBase
    {
        public PreviewCsvbSelectViewModel()
        {}
    }
}
