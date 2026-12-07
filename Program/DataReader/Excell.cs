using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;

namespace DataHandler
{
    // Le righe vengono accumulate in memoria con Add() e scritte in un colpo solo con
    // Flush() a fine scarico: aprire e salvare l'xlsx per ognuna delle (fino a ~4800)
    // misure sarebbe lentissimo e l'ESP32 aspetta "Ok" solo per 10 secondi.
    public class ExcelWriter
    {
        private const string Source = "ExcelWriter";
        private const string FirstHeader = "Ricevuto il";

        private static readonly string[] Headers =
        {
            FirstHeader,
            "Sensore",
            "Potenza (dBm)",
            "Potenza assoluta (mW)",
            "Is Haarp"          // ultima colonna
        };

        private sealed record PendingRow(
            DateTime Received, int Sensor, double? PowerDbm, double? AbsoluteMw, bool IsHaarp);

        private readonly List<PendingRow> _pending = new();

        public int PendingCount => _pending.Count;

        // sensor: 1..3 (le misure arrivano a gruppi di 3: pin 34, 35, 32)
        public void Add(Data data, RadioMeasurements? measurements, int sensor)
        {
            if (data is not RadioWave)
            {
                DebugLogger.Warning(Source, $"Unsupported data type: {data.GetType().Name}");
                return;
            }

            if (measurements is null)
            {
                DebugLogger.Warning(Source, "RadioMeasurements is null");
                return;
            }

            _pending.Add(new PendingRow(
                DateTime.Now,
                sensor,
                measurements.PowerDbm,
                measurements.AbsolutePowerMilliwatt,
                measurements.IsHaarp));
        }

        // Scarta le righe in attesa (scarico annullato o con errori: l'ESP32 le rimanda).
        public void DiscardPending() => _pending.Clear();

        // Scrive tutte le righe in attesa. Lancia l'eccezione se il salvataggio fallisce
        // (es. file aperto in Excel), cosi' il chiamante NON invia "Ok" all'ESP32.
        public void Flush()
        {
            if (_pending.Count == 0)
                return;

            DebugLogger.Enter(Source, "Flush");

            try
            {
                string filePath = Path.Combine(AppContext.BaseDirectory, "RadioData.xlsx");

                ArchiveIfOldFormat(filePath);

                using XLWorkbook workbook = File.Exists(filePath)
                    ? new XLWorkbook(filePath)
                    : new XLWorkbook();

                IXLWorksheet worksheet = workbook.Worksheets.Any()
                    ? workbook.Worksheet(1)
                    : workbook.Worksheets.Add("RadioWave");

                int row = worksheet.LastRowUsed()?.RowNumber() + 1 ?? 1;

                if (row == 1)
                {
                    for (int i = 0; i < Headers.Length; i++)
                        worksheet.Cell(1, i + 1).Value = Headers[i];

                    row = 2;
                }

                foreach (PendingRow r in _pending)
                {
                    worksheet.Cell(row, 1).Value = r.Received;
                    worksheet.Cell(row, 1).Style.DateFormat.Format = "dd/MM/yyyy HH:mm:ss";
                    worksheet.Cell(row, 2).Value = r.Sensor;

                    // "Potenza: null": la cella resta vuota
                    if (r.PowerDbm.HasValue)
                        worksheet.Cell(row, 3).Value = r.PowerDbm.Value;

                    // potenza fuori range: la cella resta vuota
                    if (r.AbsoluteMw.HasValue)
                        worksheet.Cell(row, 4).Value = r.AbsoluteMw.Value;

                    worksheet.Cell(row, 5).Value = r.IsHaarp ? "Si" : "No";

                    row++;
                }

                worksheet.Columns().AdjustToContents();
                workbook.SaveAs(filePath);

                DebugLogger.Info(Source, $"{_pending.Count} righe scritte in {filePath}");
                DebugLogger.Exit(Source, "Flush");
            }
            catch (Exception ex)
            {
                DebugLogger.Error(Source, "Error writing to Excel", ex);
                DebugLogger.Exit(Source, "Flush");
                throw;
            }
            finally
            {
                // in caso di errore l'ESP32 non riceve "Ok" e rimanda tutto: niente duplicati
                _pending.Clear();
            }
        }

        // Un RadioData.xlsx creato con le vecchie colonne viene rinominato, cosi' non si
        // mischiano righe di formati diversi nello stesso foglio.
        private static void ArchiveIfOldFormat(string filePath)
        {
            if (!File.Exists(filePath))
                return;

            bool current;
            using (XLWorkbook wb = new XLWorkbook(filePath))
            {
                IXLWorksheet? ws = wb.Worksheets.FirstOrDefault();
                current = ws == null || ws.Cell(1, 1).GetString() == FirstHeader;
            }

            if (current)
                return;

            string archived = Path.Combine(
                Path.GetDirectoryName(filePath)!,
                $"RadioData_old_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx");

            File.Move(filePath, archived);
            DebugLogger.Warning(Source, $"Vecchio formato Excel archiviato in {archived}");
        }
    }
}
