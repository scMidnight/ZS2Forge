using System;
using System.ComponentModel;
using System.Globalization;

namespace ZS2Forge.Pages
{
    /// <summary>
    /// 一行变量。跟 SwitchRow 的区别：值不是 bool，可能是整数、小数或字符串，
    /// 所以用 object 装，显示时再转成人看的文本。
    /// </summary>
    public class VariableRow : INotifyPropertyChanged
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";

        private object _value = 0;
        public object Value
        {
            get => _value;
            set
            {
                _value = value;
                OnPropertyChanged(nameof(Value));
                OnPropertyChanged(nameof(ValueText));
                OnPropertyChanged(nameof(IsNonZero));
            }
        }

        public string NameText => Name.Length > 0 ? Name : "(未命名)";

        public string ValueText => _value switch
        {
            null => "0",
            bool b => b ? "true" : "false",
            string s => s.Length == 0 ? "(空)" : s,
            double d when d == Math.Floor(d) && Math.Abs(d) < 1e15
                => ((long)d).ToString(CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture) ?? "0",
            _ => _value.ToString() ?? "0"
        };

        /// <summary>值列上色用：非 0 显示成绿色，一眼看出哪些变量被写过。</summary>
        public bool IsNonZero
        {
            get
            {
                switch (_value)
                {
                    case null: return false;
                    case string s: return s.Length > 0;
                    case bool b: return b;
                    default:
                        try { return Convert.ToDouble(_value, CultureInfo.InvariantCulture) != 0; }
                        catch { return true; }
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
