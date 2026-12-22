using System.Windows;
using Microsoft.Win32;

namespace MarketReplayLab.Wpf.Export
{
    public interface ISaveRunDialog { string ChoosePath(string suggestedFileName); }
    public sealed class SaveRunDialog : ISaveRunDialog
    {
        private readonly Window owner;
        public SaveRunDialog(Window owner) { this.owner = owner; }
        public string ChoosePath(string suggestedFileName)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save historical simulation run", FileName = suggestedFileName,
                Filter = "MarketReplayLab run (*.mrlrun.zip)|*.mrlrun.zip", DefaultExt = ".mrlrun.zip",
                AddExtension = true, OverwritePrompt = true, CheckPathExists = true
            };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }
    }
}
