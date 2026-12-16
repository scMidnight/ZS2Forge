using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace ZS2Forge.Pages
{
    public class SwitchRow : INotifyPropertyChanged
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";

        private bool _value;
        public bool Value
        {
            get => _value;
            set
            {
                if (_value == value) return;
                _value = value;
                OnPropertyChanged(nameof(Value));
                OnPropertyChanged(nameof(ValueText));
            }
        }

        public string NameText => Name.Length > 0 ? Name : "(未命名)";
        public string ValueText => _value ? "ON" : "OFF";

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
