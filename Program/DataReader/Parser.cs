using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DataHandler
{
    // Righe inviate dall'ESP32 (vedi Esp32_Code.ino):
    //   Potenza: -45.20          -> RadioWave
    //   Potenza: null            -> RadioWave senza segnale
    //   Battery85                -> Battery
    //   ERROR: blocco 3 mancante o corrotto  -> Error (anche senza '.' finale)
    //   Nessun dato              -> NoData
    class Parser
    {
        private List<Token> TokenList = new();
        private int Cursor;

        public void Set(List<Token> tokenList)
        {
            TokenList = tokenList;
            Cursor = 0;
        }

        public Data StartParsing()
        {
            if (TokenList.Count == 0)
                throw new Exception("No tokens to parse.");

            return Current.Value switch
            {
                "Potenza" => ParseRadioWave(),
                "Battery" => ParseBattery(),
                "ERROR"   => ParseError(),
                "Nessun"  => ParseNoData(),
                _ => throw new Exception(
                    $"Unexpected data type: {Current.Value}")
            };
        }

        private Token Current => TokenList[Cursor];

        private bool AtEnd => Cursor >= TokenList.Count;

        private Token Advance()
        {
            return TokenList[Cursor++];
        }

        private void Expect(TokenType type)
        {
            if (AtEnd || Current.Type != type)
            {
                throw new Exception(
                    $"Expected {type}, found " +
                    (AtEnd ? "end of tokens." : $"{Current.Type}."));
            }

            Advance();
        }

        private bool AtNumber =>
            !AtEnd && (Current.Type == TokenType.IntValue || Current.Type == TokenType.FloatValue);

        // InvariantCulture: con cultura it-IT "3.87" verrebbe letto come 387
        private double ReadNumber(string name)
        {
            if (!AtNumber)
            {
                throw new Exception(
                    $"Expected number for '{name}', found " +
                    (AtEnd ? "end of tokens." : $"{Current.Type}."));
            }

            return double.Parse(Advance().Value, CultureInfo.InvariantCulture);
        }

        private void EnsureEnd(string what)
        {
            if (!AtEnd)
                throw new Exception($"Unexpected token after {what}: '{Current.Value}'.");
        }

        private RadioWave ParseRadioWave()
        {
            Advance();                    // "Potenza"
            Expect(TokenType.Colon);

            RadioWave radioWave = new RadioWave();

            if (!AtEnd && Current.Type == TokenType.Identifier && Current.Value == "null")
            {
                Advance();
                radioWave.Power = null;
            }
            else
            {
                radioWave.Power = ReadNumber("Potenza");
            }

            EnsureEnd("Potenza");

            DebugLogger.Info("Parser",
                $"RadioWave parsed: Power={(radioWave.Power.HasValue ? radioWave.Power.Value.ToString(CultureInfo.InvariantCulture) : "null")}");

            return radioWave;
        }

        private Battery ParseBattery()
        {
            Advance();                    // "Battery"

            // "Battery85" (formato dello sketch) oppure "Battery: 85"
            if (!AtEnd && Current.Type == TokenType.Colon)
                Advance();

            Battery battery = new Battery
            {
                Charge = (float)ReadNumber("Battery")
            };

            EnsureEnd("Battery");

            DebugLogger.Info("Parser", $"Battery parsed: Charge={battery.Charge}");

            return battery;
        }

        private Error ParseError()
        {
            Advance();                    // "ERROR"
            Expect(TokenType.Colon);

            var sb = new StringBuilder();

            // il messaggio arriva fino a fine riga; un '.' finale e' facoltativo
            while (!AtEnd && Current.Type != TokenType.Dot)
            {
                if (sb.Length > 0)
                    sb.Append(' ');

                sb.Append(Advance().Value);
            }

            if (!AtEnd)
                Advance();                // '.' finale

            Error error = new Error
            {
                Type = sb.Length > 0 ? sb.ToString() : "sconosciuto"
            };

            DebugLogger.Info("Parser", $"Error parsed: Type={error.Type}");

            return error;
        }

        private NoData ParseNoData()
        {
            Advance();                    // "Nessun"

            if (!AtEnd && Current.Value == "dato")
                Advance();

            EnsureEnd("Nessun dato");
            return new NoData();
        }
    }
}
