using System.Reflection;
using Avalonia.Controls;

namespace MSG00.Translation.UI.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            // the assembly version of the exe (MSG00.Translation.UI.Desktop.csproj)
            if (Assembly.GetEntryAssembly()?.GetName().Version is { } version)
            {
                Title += $" {version.ToString(3)}";
            }
        }
    }
}
