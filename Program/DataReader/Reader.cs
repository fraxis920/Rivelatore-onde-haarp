using System.IO.Ports;
using System;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;

namespace DataHandler
{
    class PortDetector
    {
        private static readonly string[] Esp32VendorIds =
        {
            "VID_303A", 
            "VID_10C4", 
            "VID_1A86"  
        };

        // Ritorna tutte le porte COM viste da Windows, con nome e PnP ID grezzi.
        public List<(string Port, string Name, string PnpId)> FindCandidatePorts()
        {
            using ManagementObjectSearcher searcher =
                new ManagementObjectSearcher(
                    "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'");

            List<(string Port, string Name, string PnpId)> devices = new();

            foreach (ManagementObject device in searcher.Get())
            {
                string? name = device["Name"]?.ToString();
                string? pnpId = device["PNPDeviceID"]?.ToString();

                if (name == null || pnpId == null)
                    continue;

                Match match = Regex.Match(name, @"\((COM\d+)\)");

                if (!match.Success)
                    continue;

                string port = match.Groups[1].Value;

                devices.Add((port, name, pnpId));

                DebugLogger.Info("PortDetector", $"Porta rilevata: {port} | {name} | {pnpId}");
            }

            return devices;
        }

        // FIX: metodo pubblico e riusabile. Filtra SOLO le porte con VID
        // effettivamente compatibile con l'ESP32, escludendo esplicitamente
        // altri microcontrollori (es. Arduino Uno "VID_2341") che potrebbero
        // essere collegati insieme e generare falsi positivi / ambiguità.
        public List<(string Port, string Name, string PnpId)> FindEsp32Ports()
        {
            var all = FindCandidatePorts();

            var esp32Devices = all.FindAll(device =>
                Esp32VendorIds.Any(vid =>
                    device.PnpId.Contains(vid, StringComparison.OrdinalIgnoreCase)));

            DebugLogger.Info(
                "PortDetector",
                $"Porte totali trovate: {all.Count} | Compatibili ESP32: {esp32Devices.Count}");

            return esp32Devices;
        }

        public string? FindPort()
        {
            var esp32Devices = FindEsp32Ports();

            if (esp32Devices.Count == 0)
            {
                DebugLogger.Error("PortDetector", "Nessun ESP32 identificato tra le porte disponibili.");
                return null;
            }

            if (esp32Devices.Count > 1)
            {
                DebugLogger.Info("PortDetector", "Trovate più porte ESP32 compatibili:");

                foreach (var device in esp32Devices)
                {
                    DebugLogger.Info("PortDetector", $"- {device.Port}: {device.Name}");
                }

                DebugLogger.Info("PortDetector", $"Seleziono la prima: {esp32Devices[0].Port}");
            }

            string selectedPort = esp32Devices[0].Port;

            DebugLogger.Info("PortDetector", $"Microcontrollore identificato sulla porta {selectedPort}");

            return selectedPort;
        }
    }

    class ReadData
    {
        private SerialPort? serial;

        public void CheckPort()
        {
            PortDetector detector = new PortDetector();

            string? port = detector.FindPort();

            if (port == null)
            {
                // FIX: prima si arrivava comunque a StartReading(null), che avrebbe
                // creato un SerialPort con nome null e sarebbe fallito con una
                // NullReferenceException/ArgumentNullException invece di un errore
                // chiaro "dispositivo non collegato".
                DebugLogger.Error("PortDetector", "Porta non trovata. Collegare il dispositivo.");
                return;
            }

            StartReading(port);
        }

        public void StartReading(string port)
        {
            serial = new SerialPort(port, 115200)
            {
                DtrEnable = true,
                RtsEnable = true,
                ReadTimeout = 10000,
                NewLine = "\n"
            };

            try
            {
                serial.Open();
                DebugLogger.Info("Reader", $"Connected to {port}");

                // Attendere il reset provocato dall'apertura della COM
                Thread.Sleep(1500);


                Lexer lexer = new Lexer();
                Parser parser = new Parser();
                ExcelWriter excelWriter = new ExcelWriter();

                //bubino metti qui la presisone del pulsante per ora è una lettura del tasto e tastiera
                if(IsKeyEPressed())
                {
                    //preova a stabilire una connessione
                    serial.WriteLine("Connected");

                    //aspetta 10s
                    await Task.Delay(10000);  

                    //connessione riuscita
                    if(serial.ByteToRead() > 0)
                    {
                        _dispatcher.Invoke(() =>
                        {
                            IsConnected = true;
                            AddLog("INFO", $"Handshake riuscito su {portName}.");
                        });
                    }
                    //connessione fallita
                    else
                    {
                        _dispatcher.Invoke(() =>
                        {
                            IsConnected = false;
                            AddLog("WARNING", $"Nessuna risposta dall'ESP32 su {portName}.");
                        });

                        //comunico al esp che lo ricevuto
                        serial.WriteLine("Connected");
                    }

                    while (serial.ReadLine() != END)
                    {
                        try
                        {
                            string line = serial.ReadLine();
                            lexer.Set(line);
                            lexer.StartLexing();
                            lexer.ResetVariable();
                            if(IsRadioWaveComplete(lexer.TokenList) || IsErrorComplete(lexer.TokenList) || IsBatteryComplete(lexer.TokenList))
                            {
                                parser.Set(lexer.TokenList);
                                Data data;
                                data = parser.StartParsing();
                                lexer.ResetList();

                                DataCalculator calculator = new DataCalculator();
                                RadioMeasurements? measurements = calculator.Calculate(data);

                                excelWriter.Write(data, measurements);

                            }
                        }
                        catch (TimeoutException ex)
                        {
                            throw new Exception($"{ex}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Error("Reader", $"{ex}");
            }
            finally
            {
                if (serial?.IsOpen == true)
                    serial.Close();
            }
        }
        private bool IsRadioWaveComplete(List<Token> tokens)
        {
            bool frequency = false;
            bool amplitude = false;
            bool duration = false;
            bool timestamp = false;
            bool type = false;
            
            for (int i = 0; i < tokens.Count - 2; i++)
            {
                if (tokens[i].Type != TokenType.Identifier)
                    continue;

                switch (tokens[i].Value)
                {
                    case "Frequenza":
                        if (tokens[i + 2].Type == TokenType.IntValue)
                            frequency = true;
                        break;

                    case "Ampiezza":
                        if (tokens[i + 2].Type == TokenType.IntValue)
                            amplitude = true;
                        break;

                    case "Durata":
                        if (tokens[i + 2].Type == TokenType.IntValue)
                            duration = true;
                        break;

                    case "Timestamp":
                        if (tokens[i + 2].Type == TokenType.IntValue)
                            timestamp = true;
                        break;

                    case "Type":
                        if (tokens[i + 2].Type == TokenType.IntValue)
                            type = true;
                        break;
                }
            }
            bool result  =  frequency &&
                            amplitude &&
                            duration &&
                            timestamp &&
                            type;

            DebugLogger.Debug("Reader", $"IsRadioWaveComplete: {result}");

            return result;
        }
        private bool IsErrorComplete(List<Token> tokens)
        {
            bool Error = false;
            bool ErrorType = false;

            foreach (Token token in tokens)
            {
                if (token.Type != TokenType.Identifier && token.Type != TokenType.Dot)
                    continue;

                switch (token.Value)
                {
                   case "ERROR":
                        Error = true;
                        break;
                    case ".":
                        ErrorType = true;
                        break;
                }
            }

            bool result = Error && ErrorType;

            DebugLogger.Debug("Reader", $"IsErrorComplete: {result}");
            
            return  result;
        }

        private bool IsBatteryComplete(List<Token> tokens)
        {
            bool adcComplete = false;
            bool batteryComplete = false;
            bool chargeComplete = false;

            for (int i = 0; i < tokens.Count - 1; i++)
            {
                if (tokens[i].Type != TokenType.Identifier)
                    continue;

                if (tokens[i].Value == "ADC" &&
                    tokens[i + 3].Type == TokenType.FloatValue)
                {
                    adcComplete = true;
                }

                if (tokens[i].Value == "Battery" &&
                    tokens[i + 2].Type == TokenType.FloatValue)
                {
                    batteryComplete = true;
                }

                if (tokens[i].Value == "Charge" &&
                    tokens[i + 2].Type == TokenType.FloatValue)
                {
                    chargeComplete = true;
                }
            }
            
            bool result = adcComplete && batteryComplete && chargeComplete;

            DebugLogger.Debug("Reader", $"IsBatteryComplete: {result}");

            return result;
        }

        bool IsKeyEPressed()
        {
            if (!Console.KeyAvailable)
                return false;

            ConsoleKeyInfo keyInfo = Console.ReadKey(intercept: true);
            return keyInfo.Key == ConsoleKey.E;
        }
    }
}