using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.IO.Ports;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace DataHandler
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly Dispatcher _dispatcher;

        // Dati di stato e connessione
        private string _title = "MICROCONTROLLER MONITOR";
        private string _deviceModel = "ESP32";
        private string _selectedPort = "COM5";
        private string _connectionStatus = "DISCONNESSO";
        private string _operatingStatus = "OFFLINE";
        private bool _isConnected = false;
        private bool _isDarkMode = true;
        private int _selectedTabIndex = 0; // 0 = Panoramica, 1 = Schema a Blocchi

        // Dati batteria (lo sketch invia solo la percentuale: "Battery85")
        private float _batteryPercentage = 87f;

        // Check dei singoli blocchi hardware
        private bool _microcontrollerOk = true;
        private bool _batteryOk = true;
        private bool _accOk = true;
        private bool _antenna1Ok = true;
        private bool _antenna2Ok = true;
        private bool _antenna3Ok = true;

        // Misurazioni radiofrequenza
        private double _power = 0;           // dBm
        private double _absolutePower = 0;   // mW
        // testi dei 4 blocchi: Sensore -> Potenza -> Potenza assoluta -> Is Haarp
        private string _sensorText = "--";
        private string _powerText = "--";
        private string _absolutePowerText = "--";
        private string _haarpText = "--";

        // Blocco selezionato nello schema per vederne i dettagli
        private HardwareBlock? _selectedBlock;

        // Thread per l'ascolto seriale in background
        private CancellationTokenSource? _serialCts;
        private Task? _serialTask;

        // Baud rate della seriale: deve coincidere con Serial.begin(115200) dello sketch ESP32
        // e con il valore usato in Reader.cs. È l'unico punto da cambiare nel ViewModel:
        // anche il testo dello schema a blocchi lo legge da qui.
        private const int BaudRate = 115200;

        // FIX: usiamo lo stesso PortDetector di Reader.cs (filtrato per VID ESP32)
        // invece di prendere alla cieca la prima porta restituita da Windows.
        private readonly PortDetector _portDetector = new();

        public MainViewModel()
        {
            _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

            AvailablePorts = new ObservableCollection<string>();
            LogEntries = new ObservableCollection<LogEntry>();
            HardwareBlocks = new ObservableCollection<HardwareBlock>();

            InitializeHardwareBlocks();
            
            // seleziono il primo blocco di default
            SelectedBlock = HardwareBlocks[0];

            // cerco le porte COM disponibili e mi metto in ascolto
            RefreshPorts();
            StartSerialListener();
        }

        #region Proprietà e Binding

        public string Title
        {
            get => _title;
            set { _title = value; OnPropertyChanged(); }
        }

        public string DeviceModel
        {
            get => _deviceModel;
            set { _deviceModel = value; OnPropertyChanged(); }
        }

        public string SelectedPort
        {
            get => _selectedPort;
            set 
            { 
                if (_selectedPort != value)
                {
                    _selectedPort = value; 
                    OnPropertyChanged(); 
                    // se cambio porta riparto con l'ascolto sulla nuova COM al volo
                    StartSerialListener();
                }
            }
        }

        public ObservableCollection<string> AvailablePorts { get; }

        public string ConnectionStatus
        {
            get => _connectionStatus;
            set { _connectionStatus = value; OnPropertyChanged(); OnPropertyChanged(nameof(ConnectionBrush)); }
        }

        public string OperatingStatus
        {
            get => _operatingStatus;
            set { _operatingStatus = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusBrush)); }
        }

        public bool IsConnected
        {
            get => _isConnected;
            set 
            { 
                _isConnected = value; 
                OnPropertyChanged(); 
                ConnectionStatus = _isConnected ? "CONNESSO" : "DISCONNESSO";
                OperatingStatus = _isConnected ? "OPERATIVO" : "OFFLINE";
            }
        }

        public bool IsDarkMode
        {
            get => _isDarkMode;
            set 
            { 
                _isDarkMode = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(ThemeToggleText));
                ApplyTheme(_isDarkMode);
            }
        }

        public string ThemeToggleText => IsDarkMode ? "TEMA CHIARO" : "TEMA SCURO";

        public int SelectedTabIndex
        {
            get => _selectedTabIndex;
            set { _selectedTabIndex = value; OnPropertyChanged(); }
        }

        // Gestione valori batteria
        public float BatteryPercentage
        {
            get => _batteryPercentage;
            set 
            { 
                _batteryPercentage = Math.Clamp(value, 0f, 100f); 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(BatteryBarWidth));
            }
        }

        public double BatteryBarWidth => (BatteryPercentage / 100.0) * 160.0;

        // Flag di stato componenti
        public bool MicrocontrollerOk
        {
            get => _microcontrollerOk;
            set 
            { 
                _microcontrollerOk = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(MicrocontrollerText));
                UpdateBlockState("ESP32", value, value ? "OK" : "ERRORE", value ? "Microcontrollore ESP32 perfettamente operativo." : "Errore hardware microcontrollore.");
            }
        }
        public string MicrocontrollerText => MicrocontrollerOk ? "OK" : "ERROR";

        public bool BatteryOk
        {
            get => _batteryOk;
            set 
            { 
                _batteryOk = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(BatteryStatusText));
                UpdateBlockState("Batteria", value, value ? "OK" : "CRITICA", value ? $"Batteria Li-Po carica al {BatteryPercentage:F0}%" : "Carica batteria troppo bassa (<10%)!");
            }
        }
        public string BatteryStatusText => BatteryOk ? "OK" : "ERROR";

        public bool AccOk
        {
            get => _accOk;
            set 
            { 
                _accOk = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(AccStatusText));
                UpdateBlockState("ACC", value, value ? "OK" : "DISCONNESSO", value ? "Sensore ACC collegato e calibrato." : "WARNING: Sensore ACC non rilevato sul bus I2C.");
            }
        }
        public string AccStatusText => AccOk ? "OK" : "ERROR";

        public bool Antenna1Ok
        {
            get => _antenna1Ok;
            set 
            { 
                _antenna1Ok = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(Antenna1Text));
                UpdateBlockState("Antenna 1 (3MHz)", value, value ? "OK" : "ASSENTE", value ? "Antenna 3 MHz pronta su Pin A0." : "ERROR: Antenna 3 MHz disconnessa.");
            }
        }
        public string Antenna1Text => Antenna1Ok ? "OK" : "ERROR";

        public bool Antenna2Ok
        {
            get => _antenna2Ok;
            set 
            { 
                _antenna2Ok = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(Antenna2Text));
                UpdateBlockState("Antenna 2 (10MHz)", value, value ? "OK" : "ASSENTE", value ? "Antenna 10 MHz pronta su Pin A1." : "ERROR: Antenna 10 MHz disconnessa.");
            }
        }
        public string Antenna2Text => Antenna2Ok ? "OK" : "ERROR";

        public bool Antenna3Ok
        {
            get => _antenna3Ok;
            set 
            { 
                _antenna3Ok = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(Antenna3Text));
                UpdateBlockState("Antenna 3 (24MHz)", value, value ? "OK" : "ASSENTE", value ? "Antenna 24 MHz pronta su Pin A2." : "ERROR: Antenna 24 MHz disconnessa.");
            }
        }
        public string Antenna3Text => Antenna3Ok ? "OK" : "ERROR";

        // Letture radio
        public double Power
        {
            get => _power;
            set { _power = value; OnPropertyChanged(); }
        }

        public double AbsolutePower
        {
            get => _absolutePower;
            set { _absolutePower = value; OnPropertyChanged(); }
        }

        public string SensorText
        {
            get => _sensorText;
            set { _sensorText = value; OnPropertyChanged(); }
        }

        public string PowerText
        {
            get => _powerText;
            set { _powerText = value; OnPropertyChanged(); }
        }

        public string AbsolutePowerText
        {
            get => _absolutePowerText;
            set { _absolutePowerText = value; OnPropertyChanged(); }
        }

        public string HaarpText
        {
            get => _haarpText;
            set { _haarpText = value; OnPropertyChanged(); }
        }

        // Colori dinamici per gli indicatori
        public Brush StatusBrush => IsConnected ? new SolidColorBrush(Color.FromRgb(0, 230, 118)) : new SolidColorBrush(Color.FromRgb(255, 82, 82));
        public Brush ConnectionBrush => IsConnected ? new SolidColorBrush(Color.FromRgb(0, 230, 118)) : new SolidColorBrush(Color.FromRgb(255, 193, 7));

        // Liste per il log e per lo schema a blocchi
        public ObservableCollection<LogEntry> LogEntries { get; }
        public ObservableCollection<HardwareBlock> HardwareBlocks { get; }

        // Misure dello scarico: compaiono (e aggiornano i blocchi sensore) solo quando
        // lo scarico e' finito e salvato su Excel
        private readonly List<MeasurementRow> _downloadRows = new();
        public ObservableCollection<MeasurementRow> Measurements { get; } = new();

        // Ultima misura di ogni sensore (pin 34, 35, 32 dello sketch)
        public ObservableCollection<SensorReading> Sensors { get; } = new()
        {
            new SensorReading(1, "Pin 34"),
            new SensorReading(2, "Pin 35"),
            new SensorReading(3, "Pin 32")
        };

        public HardwareBlock? SelectedBlock
        {
            get => _selectedBlock;
            set { _selectedBlock = value; OnPropertyChanged(); }
        }

        #endregion

        #region Lettura seriale e gestione dati

        private void InitializeHardwareBlocks()
        {
            HardwareBlocks.Add(new HardwareBlock { Name = "ESP32", Type = "Microcontrollore", StatusText = "OK", IsOk = true, Details = "Microcontrollore principale ESP32. Frequenza 240MHz, Flash 4MB." });
            HardwareBlocks.Add(new HardwareBlock { Name = "Batteria", Type = "Alimentazione", StatusText = "OK", IsOk = true, Details = "Batteria Li-Po 3.7V. Carica: 87%." });
            HardwareBlocks.Add(new HardwareBlock { Name = "ACC", Type = "Sensore", StatusText = "OK", IsOk = true, Details = "Sensore Accelerometro/Inclinazione collegato a ESP32." });
            HardwareBlocks.Add(new HardwareBlock { Name = "Antenna 1 (3MHz)", Type = "Antenna HF", StatusText = "OK", IsOk = true, Details = "Modulo Antenna 3 MHz collegato al Pin analogico A0." });
            HardwareBlocks.Add(new HardwareBlock { Name = "Antenna 2 (10MHz)", Type = "Antenna HF", StatusText = "OK", IsOk = true, Details = "Modulo Antenna 10 MHz collegato al Pin analogico A1." });
            HardwareBlocks.Add(new HardwareBlock { Name = "Antenna 3 (24MHz)", Type = "Antenna HF", StatusText = "OK", IsOk = true, Details = "Modulo Antenna 24 MHz collegato al Pin analogico A2." });
            HardwareBlocks.Add(new HardwareBlock { Name = "Interfaccia PC", Type = "Comunicazione", StatusText = "OK", IsOk = true, Details = $"Connessione seriale USB (UART COM @ {BaudRate} Baud)." });
        }

        public void AddLog(string level, string message)
        {
            _dispatcher.Invoke(() =>
            {
                LogEntries.Insert(0, new LogEntry
                {
                    Timestamp = DateTime.Now.ToString("HH:mm:ss"),
                    Level = level,
                    Message = message
                });

                if (LogEntries.Count > 100)
                {
                    LogEntries.RemoveAt(LogEntries.Count - 1);
                }
            });
        }

        private void UpdateBlockState(string name, bool isOk, string statusText, string details)
        {
            foreach (var block in HardwareBlocks)
            {
                if (block.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || block.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    block.IsOk = isOk;
                    block.StatusText = statusText;
                    block.Details = details;
                }
            }
        }

        public void RefreshPorts()
        {
            try
            {
                AvailablePorts.Clear();

                // FIX: SerialPort.GetPortNames() ritorna TUTTE le porte COM viste da
                // Windows, senza ordine garantito e senza distinguere quale dispositivo
                // sia collegato a quale porta. Se erano collegati sia un Arduino Uno
                // che un ESP32, il codice prendeva "AvailablePorts[0]" alla cieca,
                // che spesso corrispondeva alla porta con indice più alto (l'ultima
                // assegnata da Windows) invece che all'ESP32 desiderato.
                // Ora usiamo lo stesso identificatore per VID di Reader.cs, che
                // riconosce esplicitamente l'ESP32 ed esclude altri Arduino.
                var esp32Ports = _portDetector.FindEsp32Ports();

                foreach (var device in esp32Ports)
                {
                    AvailablePorts.Add(device.Port);
                }

                if (AvailablePorts.Count > 0)
                {
                    if (!AvailablePorts.Contains(SelectedPort))
                    {
                        SelectedPort = AvailablePorts[0];
                    }
                }
                else
                {
                    // FIX: niente più fallback fittizio su "COM5". Aggiungere una
                    // porta finta faceva sì che l'app tentasse comunque di aprirla:
                    // se quella porta esisteva per un altro dispositivo, serial.Open()
                    // riusciva comunque e l'interfaccia mostrava "CONNESSO" anche
                    // se l'ESP32 non era affatto collegato.
                    SelectedPort = string.Empty;
                    IsConnected = false;
                    AddLog("WARNING", "Nessun dispositivo ESP32 rilevato sulle porte COM disponibili.");
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Error("ViewModel", "Errore nella ricerca porte seriali", ex);
            }
        }

        public void StartSerialListener()
        {
            // stoppo eventuali letture precedenti in background
            _serialCts?.Cancel();
            Task? previous = _serialTask;

            _serialCts = new CancellationTokenSource();
            CancellationToken token = _serialCts.Token;

            string portToOpen = SelectedPort;

            _serialTask = Task.Run(() =>
            {
                // aspetto che il listener precedente abbia chiuso la porta, altrimenti
                // la nuova Open() fallirebbe (porta ancora occupata) e resteremmo offline
                try { previous?.Wait(); } catch { }

                if (token.IsCancellationRequested)
                    return;

                ListenToSerialPort(portToOpen, token);
            });
        }

        // Handshake con l'ESP32: il PC manda "Connected", l'ESP32 risponde "Received".
        private bool Handshake(SerialPort serial, CancellationToken token, int maxAttempts = 15)
        {
            if (!serial.IsOpen)
                return false;

            int originalTimeout = serial.ReadTimeout;
            serial.ReadTimeout = 1500; // l'ESP32 aspetta 1 s, qui ho un po' di margine

            try
            {
                for (int attempt = 1; attempt <= maxAttempts && !token.IsCancellationRequested; attempt++)
                {
                    try
                    {
                        serial.DiscardInBuffer();
                        serial.WriteLine("Connected");
                        DebugLogger.SentLine("Connected");

                        string reply = serial.ReadLine().Trim();
                        DebugLogger.ReceivedLine(reply);

                        if (reply == "Received")
                        {
                            AddLog("INFO", $"Handshake riuscito al tentativo {attempt}.");
                            return true;
                        }
                    }
                    catch (TimeoutException)
                    {
                        // nessuna risposta in tempo: riprovo
                    }

                    if (!token.IsCancellationRequested)
                        AddLog("WARNING", $"Handshake fallito (tentativo {attempt}/{maxAttempts}).");
                }

                return false; // dopo tutti i tentativi falliti NON è connesso
            }
            finally
            {
                serial.ReadTimeout = originalTimeout;
            }
        }

        private void ListenToSerialPort(string portName, CancellationToken token)
        {
            if (string.IsNullOrEmpty(portName))
            {
                _dispatcher.Invoke(() =>
                {
                    IsConnected = false;
                    AddLog("WARNING", "Nessuna porta valida selezionata: dispositivo non collegato.");
                });
                return;
            }

            SerialPort? serial = null;
            try
            {
                serial = new SerialPort(portName, BaudRate)
                {
                    DtrEnable = true,
                    RtsEnable = true,
                    ReadTimeout = 2500,
                    NewLine = "\n"
                };

                serial.Open();

                _dispatcher.Invoke(() =>
                {
                    OperatingStatus = "HANDSHAKE...";
                    AddLog("INFO", $"Porta {portName} aperta, avvio handshake...");
                });

                // l'apertura della COM resetta l'ESP32 (DTR): aspetto che riparta
                Thread.Sleep(1500);

                // "CONNESSO" solo se l'ESP32 risponde davvero all'handshake
                if (!Handshake(serial, token))
                {
                    if (!token.IsCancellationRequested)
                    {
                        _dispatcher.Invoke(() =>
                        {
                            IsConnected = false;
                            AddLog("ERROR", $"Handshake fallito su {portName}: l'ESP32 non risponde.");
                        });
                    }
                    return; // il finally chiude la porta
                }

                _dispatcher.Invoke(() =>
                {
                    IsConnected = true;
                    AddLog("INFO", $"Handshake riuscito: ESP32 connesso su {portName} @ {BaudRate} baud.");
                });

                Lexer lexer = new Lexer();
                Parser parser = new Parser();
                DataCalculator calculator = new DataCalculator();
                ExcelWriter excelWriter = new ExcelWriter();

                // false se almeno una riga dello scarico corrente non è stata elaborata
                bool downloadOk = true;

                // le misure arrivano a gruppi di 3 (pin 34, 35, 32): il numero d'ordine
                // della riga nello scarico dice da quale sensore arriva
                int sampleIndex = 0;

                while (!token.IsCancellationRequested && serial.IsOpen)
                {
                    string line = string.Empty;

                    try
                    {
                        line = serial.ReadLine().Trim();
                        if (line.Length == 0)
                            continue;

                        // eco dell'handshake (se il PC ha mandato "Connected" più volte)
                        if (line == "Received")
                            continue;

                        if (line == "END")
                        {
                            bool saved = downloadOk;

                            if (saved)
                            {
                                // un solo salvataggio Excel per tutto lo scarico
                                try
                                {
                                    int rows = excelWriter.PendingCount;
                                    excelWriter.Flush();
                                    AddLog("INFO", $"{rows} misure salvate su Excel.");
                                }
                                catch (Exception ex)
                                {
                                    saved = false;
                                    _dispatcher.Invoke(() => _downloadRows.Clear());
                                    DebugLogger.Error("ExcelWriter", $"Errore salvataggio Excel: {ex.Message}");
                                    AddLog("ERROR", $"Errore salvataggio Excel: {ex.Message}");
                                }
                            }
                            else
                            {
                                excelWriter.DiscardPending();
                                _dispatcher.Invoke(() => _downloadRows.Clear());
                            }

                            // tabella e blocchi sensore si aggiornano solo a salvataggio riuscito
                            if (saved)
                                _dispatcher.Invoke(() => CommitDownload());

                            if (saved)
                            {
                                // "Ok" all'ESP32 solo a scarico salvato, così può svuotare la
                                // memoria senza perdere dati
                                serial.WriteLine("Ok");
                                DebugLogger.Info("SerialListener", $"Comando Ok inviato alla porta {portName}");
                                AddLog("INFO", "Scarico dati completato.");
                            }
                            else
                            {
                                AddLog("ERROR", "Scarico completato con errori: Ok non inviato, i dati restano sull'ESP32.");
                            }

                            downloadOk = true;
                            sampleIndex = 0;
                            continue;
                        }

                        lexer.Set(line + " "); // lo spazio finale: il lexer non legge l'ultimo carattere
                        lexer.StartLexing();
                        lexer.ResetVariable();

                        parser.Set(lexer.TokenList);
                        Data dataParsed = parser.StartParsing();
                        lexer.ResetList();

                        // "Battery.." apre sempre uno scarico: riparto dal sensore 1
                        if (dataParsed is Battery)
                        {
                            downloadOk = true;
                            sampleIndex = 0;
                            excelWriter.DiscardPending();
                        }

                        int sensor = sampleIndex % 3 + 1;
                        if (dataParsed is RadioWave)
                            sampleIndex++;

                        // qua aggiorniamo l'interfaccia principale al volo
                        _dispatcher.Invoke(() => ProcessTelemetryData(dataParsed, calculator, excelWriter, sensor));
                    }
                    catch (TimeoutException)
                    {
                        // timeout normale quando l'ESP32 non sta mandando dati
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is UnauthorizedAccessException)
                    {
                        // cavo scollegato o porta persa: esco, il finally mette DISCONNESSO
                        DebugLogger.Error("SerialListener", $"Porta {portName} persa: {ex.Message}");
                        break;
                    }
                    catch (Exception ex)
                    {
                        // riga malformata: la salto, ma niente Ok finale (i dati restano sull'ESP32)
                        lexer.ResetVariable();
                        lexer.ResetList();
                        downloadOk = false;
                        DebugLogger.Error("SerialListener", $"Riga non valida \"{line}\"", ex);
                        AddLog("ERROR", $"Riga non valida: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                _dispatcher.Invoke(() =>
                {
                    IsConnected = false;
                    AddLog("WARNING", $"In attesa di connessione sulla porta {portName}...");
                });
                DebugLogger.Error("SerialListener", $"Impossibile aprire la porta {portName}: {ex.Message}");
            }
            finally
            {
                if (serial?.IsOpen == true)
                {
                    serial.Close();
                }
                serial?.Dispose();

                _dispatcher.Invoke(() =>
                {
                    if (IsConnected)
                    {
                        IsConnected = false;
                        AddLog("WARNING", $"Connessione con la porta {portName} interrotta.");
                    }
                });
            }
        }

        // Accumula la riga per Excel e per la tabella (il salvataggio vero e la
        // visualizzazione avvengono a "END", vedi CommitDownload).
        private void ProcessTelemetryData(Data dataParsed, DataCalculator calculator, ExcelWriter excelWriter, int sensor)
        {
            if (dataParsed is Battery b)
            {
                _downloadRows.Clear(); // "Battery.." apre un nuovo scarico
                BatteryPercentage = b.Charge;
                BatteryOk = b.Charge >= 10f;
                AddLog("INFO", $"Telemetria batteria: {BatteryPercentage:F0}%");
            }
            else if (dataParsed is RadioWave rw)
            {
                RadioMeasurements? measurements = calculator.Calculate(rw);
                if (measurements != null)
                {
                    _downloadRows.Add(new MeasurementRow
                    {
                        Sensor = sensor,
                        PowerDbm = measurements.PowerDbm,
                        AbsolutePowerMw = measurements.AbsolutePowerMilliwatt,
                        IsHaarp = measurements.IsHaarp
                    });

                    excelWriter.Add(rw, measurements, sensor);
                }
            }
            else if (dataParsed is Error err)
            {
                AddLog("ERROR", $"Errore dal microcontrollore: {err.Type}");
            }
            else if (dataParsed is NoData)
            {
                AddLog("INFO", "L'ESP32 non ha dati da scaricare.");
            }
        }

        // Chiamato a fine scarico, solo se l'Excel e' stato salvato: riempie la tabella
        // e porta in primo piano l'ultima misura di ogni sensore.
        private void CommitDownload()
        {
            if (_downloadRows.Count == 0)
                return;

            foreach (MeasurementRow row in _downloadRows)
            {
                Measurements.Add(row);
                if (Measurements.Count > 5000)
                    Measurements.RemoveAt(0);
            }

            foreach (SensorReading reading in Sensors)
            {
                MeasurementRow? last = _downloadRows.FindLast(r => r.Sensor == reading.Number);
                if (last != null)
                    reading.Update(last);
            }

            // ultima misura in assoluto (card singole Potenza / Potenza assoluta / Haarp)
            MeasurementRow latest = _downloadRows[^1];
            Power = latest.AbsolutePowerMw.HasValue ? latest.PowerDbm ?? 0 : 0;
            AbsolutePower = latest.AbsolutePowerMw ?? 0;

            // i 4 blocchi, nell'ordine: Sensore, Potenza, Potenza assoluta, Is Haarp
            SensorText = latest.SensorText;
            PowerText = latest.PowerText;
            AbsolutePowerText = latest.AbsolutePowerText;
            HaarpText = latest.Haarp;

            AddLog("INFO", $"Scarico: {_downloadRows.Count} misure, ultima: {latest.SensorText} {latest.PowerText}.");
            _downloadRows.Clear();
        }

        public void ToggleTheme()
        {
            IsDarkMode = !IsDarkMode;
        }

        private void ApplyTheme(bool isDark)
        {
            var res = Application.Current.Resources;
            if (isDark)
            {
                // colori tema scuro
                res["BgBrush"] = new SolidColorBrush(Color.FromRgb(0x09, 0x0A, 0x0E));
                res["CardBgBrush"] = new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x1D));
                res["CardHeaderBgBrush"] = new SolidColorBrush(Color.FromRgb(0x19, 0x1C, 0x28));
                res["BorderBrush"] = new SolidColorBrush(Color.FromRgb(0x26, 0x2B, 0x3D));
                res["TextPrimaryBrush"] = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
                res["TextSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                res["ButtonBgBrush"] = new SolidColorBrush(Color.FromRgb(0x1A, 0x1E, 0x2B));
                res["ButtonHoverBgBrush"] = new SolidColorBrush(Color.FromRgb(0x28, 0x2E, 0x42));
                res["DiagramBgBrush"] = new SolidColorBrush(Color.FromRgb(0x0D, 0x0E, 0x14));
                res["ComboBgBrush"] = new SolidColorBrush(Color.FromRgb(0x18, 0x1B, 0x26));
            }
            else
            {
                // colori tema chiaro/bianco
                res["BgBrush"] = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
                res["CardBgBrush"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
                res["CardHeaderBgBrush"] = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                res["BorderBrush"] = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
                res["TextPrimaryBrush"] = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
                res["TextSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
                res["ButtonBgBrush"] = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                res["ButtonHoverBgBrush"] = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
                res["DiagramBgBrush"] = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
                res["ComboBgBrush"] = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
            }
        }

        #endregion

        #region INotifyPropertyChanged
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
        #endregion
    }
}