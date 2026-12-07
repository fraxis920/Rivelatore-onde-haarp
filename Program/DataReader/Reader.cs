using System.IO.Ports;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;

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

        // Filtra SOLO le porte con VID compatibile con l'ESP32, escludendo
        // altri microcontrollori (es. Arduino Uno "VID_2341").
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

        public event Action<bool>? ConnectionChanged;
        public event Action<string, string>? LogRaised; // (livello, messaggio)

        private void RaiseLog(string level, string message)
        {
            LogRaised?.Invoke(level, message);
        }

        public void CheckPort()
        {
            PortDetector detector = new PortDetector();

            string? port = detector.FindPort();

            if (port == null)
            {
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

                // per ora il "pulsante" è la lettura del tasto E da tastiera
                if (IsKeyEPressed())
                {
                    if (!Connected())
                    {
                        DebugLogger.Error("Reader", "Handshake fallito: l'ESP32 non ha risposto.");
                        RaiseLog("ERROR", "Handshake fallito: l'ESP32 non ha risposto.");
                        return; // il finally chiude la porta
                    }

                    string line = serial.ReadExisting();

                    try
                    {
                        //dividi la stringa in token
                        lexer.Set(line);
                        lexer.StartLexing();
                        lexer.ResetVariable();

                        parser.Set(lexer.TokenList);

                        Data data = parser.StartParsing();
                        lexer.ResetList();

                        DataCalculator calculator = new DataCalculator();
                        RadioMeasurements? measurements = calculator.Calculate(data);

                        excelWriter.Add(data, measurements, 1);
                        excelWriter.Flush();

                        serial.WriteLine("Ok");  
                        DebugLogger.Info("Reader", $"Comando ok inviato alla porta {port}");                     
                    }
                    catch (Exception ex)
                    {
                        // una riga malformata non deve interrompere tutto lo scarico
                        DebugLogger.Error("Reader", $"Riga non valida \"{line}\"", ex);
                        RaiseLog("ERROR", $"Riga non valida: {ex.Message}");
                    }
                }

                RaiseLog("INFO", "Scarico dati completato.");

            }
            catch (TimeoutException ex)
            {
                DebugLogger.Error("Reader", "Timeout in lettura seriale", ex);
                RaiseLog("ERROR", "Timeout: l'ESP32 non risponde più.");
            }
            catch (Exception ex)
            {
                DebugLogger.Error("Reader", $"{ex}");
                RaiseLog("ERROR", ex.Message);
            }
            finally
            {
                if (serial?.IsOpen == true)
                    serial.Close();

                ConnectionChanged?.Invoke(false);
            }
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
                    i + 3 < tokens.Count &&
                    tokens[i + 3].Type == TokenType.FloatValue)
                {
                    adcComplete = true;
                }

                if (tokens[i].Value == "Battery" &&
                    i + 2 < tokens.Count &&
                    tokens[i + 2].Type == TokenType.FloatValue)
                {
                    batteryComplete = true;
                }

                if (tokens[i].Value == "Charge" &&
                    i + 2 < tokens.Count &&
                    tokens[i + 2].Type == TokenType.FloatValue)
                {
                    chargeComplete = true;
                }
            }

            bool result = adcComplete && batteryComplete && chargeComplete;

            DebugLogger.Debug("Reader", $"IsBatteryComplete: {result}");

            return result;
        }

        private bool IsKeyEPressed()
        {
            try
            {
                if (!Console.KeyAvailable)
                    return false;

                ConsoleKeyInfo keyInfo = Console.ReadKey(intercept: true);
                return keyInfo.Key == ConsoleKey.E;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (System.IO.IOException)
            {
                return false;
            }
        }

        // Handshake: il PC manda "Connected", l'ESP32 risponde "Received".
        // Versione sincrona (StartReading non è async): ReadLine() aspetta già
        // da solo la risposta, quindi non servono Task.Delay.
        private bool Connected(int maxAttempts = 15)
        {
            if (serial == null || !serial.IsOpen)
                return false;

            int originalTimeout = serial.ReadTimeout;
            serial.ReadTimeout = 1500; // l'ESP32 aspetta 1 s, qui ho un po' di margine

            try
            {
                for (int attempt = 1; attempt <= maxAttempts; attempt++)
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
                            ConnectionChanged?.Invoke(true);
                            RaiseLog("INFO", $"Handshake riuscito al tentativo {attempt}.");
                            return true;
                        }
                    }
                    catch (TimeoutException)
                    {
                        // nessuna risposta in tempo: riprovo
                    }

                    RaiseLog("WARNING", $"Handshake fallito (tentativo {attempt}/{maxAttempts}).");
                }

                ConnectionChanged?.Invoke(false);
                return false; // prima restituiva true anche dopo 15 fallimenti
            }
            finally
            {
                serial.ReadTimeout = originalTimeout;
            }
        }
    }
}