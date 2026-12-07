namespace DataHandler
{
    public abstract class Data
    {
    }

    // "Battery85" -> Charge = 85
    class Battery : Data
    {
        public float Charge { get; set; }
    }

    // "Potenza: -45.20" -> Power = -45.20 (dBm)
    // "Potenza: null"   -> Power = null    (sensore senza segnale)
    class RadioWave : Data
    {
        public double? Power { get; set; }
    }

    // "Nessun dato": l'ESP32 non ha niente da scaricare
    class NoData : Data
    {
    }

    public class RadioMeasurements : Data
    {
        public double? PowerDbm { get; set; }
        // null = potenza fuori range (lettura non valida): non e' un numero utilizzabile
        public double? AbsolutePowerMilliwatt { get; set; }
        public bool IsHaarp { get; set; }
    }

    class Status : Data
    {
        public Parameters? Battery { get; set; }
        public Parameters? Antenna1 { get; set; }
        public Parameters? Antenna2 { get; set; }
        public Parameters? Antenna3 { get; set; }
    }

    class Parameters
    {
        public bool Functionality { get; set; }
        public Error? Error { get; set; }
    }

    class Error : Data
    {
        public string? Type { get; set; }
    }
}
