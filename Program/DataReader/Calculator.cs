namespace DataHandler
{
    public class DataCalculator
    {
        // Intervallo plausibile della potenza in dBm. Il sensore (mV / 25 - 84) con
        // l'ADC dell'ESP32 (0..3300 mV) produce da -84 a circa +48 dBm: fuori da questo
        // intervallo la lettura e' sbagliata. Senza controllo Math.Pow(10, dBm / 10)
        // restituisce Infinity (es. 2.600.000 dBm), che non si puo' salvare ne' mostrare.
        private const double MinValidDbm = -100.0;
        private const double MaxValidDbm = 60.0;

        // Calcola le grandezze derivate dalla riga "Potenza: <dBm>".
        public RadioMeasurements? Calculate(Data data)
        {
            DebugLogger.Enter("DataCalculator", "Calculate");

            if (data is not RadioWave wave)
            {
                DebugLogger.Warning(
                    "DataCalculator",
                    $"Unsupported data type: {data.GetType().Name}"
                );

                DebugLogger.Exit("DataCalculator", "Calculate", null);
                return null;
            }

            double? absoluteMilliwatt;

            if (!wave.Power.HasValue)
            {
                // "Potenza: null" = nessun segnale = potenza zero
                absoluteMilliwatt = 0.0;
            }
            else if (wave.Power.Value < MinValidDbm || wave.Power.Value > MaxValidDbm)
            {
                DebugLogger.Warning(
                    "DataCalculator",
                    $"Potenza fuori range: {wave.Power.Value} dBm (valido {MinValidDbm}..{MaxValidDbm})"
                );
                absoluteMilliwatt = null;
            }
            else
            {
                double mw = Math.Pow(10.0, wave.Power.Value / 10.0);
                absoluteMilliwatt = double.IsFinite(mw) ? mw : null;
            }

            RadioMeasurements measurements = new RadioMeasurements
            {
                PowerDbm = wave.Power,
                AbsolutePowerMilliwatt = absoluteMilliwatt,
                IsHaarp = absoluteMilliwatt == 0.0
            };

            DebugLogger.Data("DataCalculator", "PowerDbm", measurements.PowerDbm);
            DebugLogger.Data("DataCalculator", "AbsolutePowerMilliwatt", measurements.AbsolutePowerMilliwatt);
            DebugLogger.Data("DataCalculator", "IsHaarp", measurements.IsHaarp);

            DebugLogger.Exit("DataCalculator", "Calculate", measurements);

            return measurements;
        }
    }
}
