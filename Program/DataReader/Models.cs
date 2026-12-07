using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace DataHandler
{
    public class LogEntry
    {
        public string Timestamp { get; set; } = DateTime.Now.ToString("HH:mm:ss");
        public string Level { get; set; } = "INFO"; // INFO, WARNING, ERROR
        public string Message { get; set; } = string.Empty;

        public Brush LevelBrush => Level switch
        {
            "ERROR" => new SolidColorBrush(Color.FromRgb(255, 82, 82)),
            "WARNING" => new SolidColorBrush(Color.FromRgb(255, 193, 7)),
            _ => new SolidColorBrush(Color.FromRgb(0, 229, 255))
        };
    }

    // Una misura dello scarico (una riga "Potenza: ...")
    public class MeasurementRow
    {
        public string Time { get; set; } = DateTime.Now.ToString("HH:mm:ss");
        public int Sensor { get; set; }
        public double? PowerDbm { get; set; }
        public double? AbsolutePowerMw { get; set; }   // null = lettura fuori range
        public bool IsHaarp { get; set; }

        public string SensorText => $"Sensore {Sensor}";
        public string PowerText =>
            !PowerDbm.HasValue ? "null"
            : AbsolutePowerMw.HasValue ? $"{PowerDbm.Value:F2} dBm"
            : "fuori range";
        public string AbsolutePowerText => AbsolutePowerMw.HasValue ? $"{AbsolutePowerMw.Value:G4} mW" : "--";
        public string Haarp => IsHaarp ? "SI" : "NO";
    }

    // Ultima misura di un sensore: alimenta un blocco "Sensore -> Potenza -> Potenza assoluta -> Is Haarp"
    public class SensorReading : INotifyPropertyChanged
    {
        private string _powerText = "--";
        private string _absolutePowerText = "--";
        private string _haarp = "--";
        private string _time = "--";

        public SensorReading(int number, string pin)
        {
            Number = number;
            Pin = pin;
        }

        public int Number { get; }
        public string Title => $"SENSORE {Number}";
        public string Pin { get; }

        public string PowerText
        {
            get => _powerText;
            private set { _powerText = value; OnPropertyChanged(); }
        }

        public string AbsolutePowerText
        {
            get => _absolutePowerText;
            private set { _absolutePowerText = value; OnPropertyChanged(); }
        }

        public string Haarp
        {
            get => _haarp;
            private set { _haarp = value; OnPropertyChanged(); OnPropertyChanged(nameof(HaarpBrush)); }
        }

        public string Time
        {
            get => _time;
            private set { _time = value; OnPropertyChanged(); }
        }

        public Brush HaarpBrush => Haarp switch
        {
            "SI" => new SolidColorBrush(Color.FromRgb(255, 193, 7)),
            "NO" => new SolidColorBrush(Color.FromRgb(0, 230, 118)),
            _ => new SolidColorBrush(Color.FromRgb(148, 163, 184))
        };

        public void Update(MeasurementRow row)
        {
            PowerText = row.PowerText;
            AbsolutePowerText = row.AbsolutePowerText;
            Haarp = row.Haarp;
            Time = row.Time;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public class HardwareBlock : INotifyPropertyChanged
    {
        private string _name = string.Empty;
        private string _type = string.Empty;
        private string _statusText = "OK";
        private bool _isOk = true;
        private string _details = string.Empty;

        public string Name
        {
            get => _name;
            set { _name = value; OnPropertyChanged(); }
        }

        public string Type
        {
            get => _type;
            set { _type = value; OnPropertyChanged(); }
        }

        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusBrush)); }
        }

        public bool IsOk
        {
            get => _isOk;
            set { _isOk = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusBrush)); OnPropertyChanged(nameof(BadgeVisibility)); }
        }

        public string Details
        {
            get => _details;
            set { _details = value; OnPropertyChanged(); }
        }

        public System.Windows.Visibility BadgeVisibility => IsOk ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;

        public Brush StatusBrush => IsOk ? 
            new SolidColorBrush(Color.FromRgb(0, 230, 118)) : 
            new SolidColorBrush(Color.FromRgb(255, 82, 82));

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
