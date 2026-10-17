using ReactiveUI;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace MSG00.Translation.UI.ViewModels
{
    public class ViewModelBase : ReactiveObject, INotifyPropertyChanged
    {
        // own event (hides ReactiveObject's) so that SetProperty notifies bindings the same way as NotifyBase
        public new event PropertyChangedEventHandler? PropertyChanged;

        protected void RaisePropertyChanged(string? propertyName)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        /// <summary>
        /// Set a property and raise a property changed event if it has changed
        /// </summary>
        protected bool SetProperty<T>(ref T property, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(property, value))
            {
                return false;
            }

            property = value;
            RaisePropertyChanged(propertyName);
            return true;
        }

        /// <summary>called once after the page is created, before it is shown; editors remember the applied state here</summary>
        public virtual Task InitializeAsync() => Task.CompletedTask;

        /// <summary>edits that were not applied to the ROM yet; asked before another page is opened</summary>
        public virtual Task<bool> HasUnappliedChangesAsync() => Task.FromResult(false);
    }
}