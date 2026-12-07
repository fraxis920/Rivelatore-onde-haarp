//valore nullo se la lettura di tensione restituisce un valore compreso tra 0 e 160

// ============================================================================
// COMANDI (ogni comando e' una riga di testo terminata da '\n')
//
//   Potenza: <valore>   : una misura (una riga per ogni misura)
//   Potenza: null       : lettura tra 0 e 160 (sensore senza segnale)
//
// PC -> ESP32
//   Connected : il PC e' collegato. Va ripetuto (per ~21 s) finche' non arriva
//               "Received". L'ESP32 smette di misurare, salva la RAM in flash
//               e inizia lo scarico.
//   Ok        : il PC ha ricevuto tutto fino a "END". Solo dopo questo
//               comando l'ESP32 svuota la memoria.
//
// ESP32 -> PC
//   Received            : ha capito "Connected"
//   Battery<percent>    : batteria residua stimata, es. Battery85
//   Potenza: <valore>   : una misura (una riga per ogni misura)
//   END                 : scarico finito, il PC deve rispondere "Ok"
//   Nessun dato         : niente da scaricare
//   ERROR: blocco N mancante o corrotto
// ============================================================================


#include <Arduino.h> 
#include <WiFi.h>
#include "esp_wifi.h"
#include "esp_bt.h"
#include "esp_sleep.h"
#include "esp32-hal-cpu.h" 
#include "driver/uart.h" 
#include <Preferences.h>

#define BAUD 115200 

const uint8_t SENSORI[3] = {34, 35, 32};

#define DURATA_BATTERIA (17UL * 60UL * 60UL * 1000UL)
#define DURATA_LIGHTSLEEP (20ULL * 1000000ULL)
#define TIME_OUT 1000UL
#define TIME_OUT_CONFERMA 10000UL

#define SOGLIA_NULLA 160
#define MISURA_NULLA 0xFFFF

#define NUMERO_MISURE_MASSIME 597
#define BLOCCHI_MASSIMI 8

Preferences memoria;

uint16_t iteration_Number = 0;
uint16_t misure[NUMERO_MISURE_MASSIME];


void setup()
{
    Serial.begin(BAUD);
    analogReadResolution(12); 

    delay(5000);

    WiFi.disconnect(true);
    WiFi.mode(WIFI_OFF);
    esp_wifi_stop();
    btStop();

    setCpuFrequencyMhz(80);
}


void loop()
{
    bool connesso = Connected();

    // Salvataggio del buffer quando pieno o quando arriva il PC.
    if ((connesso || iteration_Number >= NUMERO_MISURE_MASSIME) && salvaMisure()) 
    {
        iteration_Number = 0; 
    }

    if (connesso)
    {
        scarica();
        return;
    }

    // Acquisizione dei tre sensori.
    if (iteration_Number + 3 <= NUMERO_MISURE_MASSIME) 
    {
        for (uint8_t k = 0; k < 3; k++)
        {
            misure[iteration_Number++] = leggi(SENSORI[k]);
        }
    }

    Serial.flush();

    // Risveglio temporizzato e tramite UART0.
    uart_set_wakeup_threshold(UART_NUM_0, 3); 
    esp_sleep_enable_uart_wakeup(UART_NUM_0); 
    esp_sleep_enable_timer_wakeup(DURATA_LIGHTSLEEP);

    esp_light_sleep_start();
}


// Attende una riga senza usare readStringUntil().
// Il timeout comprende tutta l'attesa, non solo l'attesa del primo carattere.
bool aspetta(const char* comando, unsigned long timeout)
{
    unsigned long inizio = millis();

    char message[32];
    uint8_t index = 0;
    bool overflow = false;

    while (millis() - inizio < timeout)
    {
        while (Serial.available() &&
               millis() - inizio < timeout)
        {
            char c = Serial.read();

            if (c == '\r')
                continue;

            if (c == '\n')
            {
                message[index] = '\0';

                if (!overflow && strcmp(message, comando) == 0)
                    return true;

                index = 0;
                overflow = false;
            }
            else if (!overflow)
            {
                if (index < sizeof(message) - 1)
                {
                    message[index++] = c;
                }
                else
                {
                    overflow = true;
                }
            }
        }

        delay(1);
    }

    return false;
}


bool Connected()
{
    if (!aspetta("Connected", TIME_OUT))
        return false;

    Serial.println(F("Received"));
    return true;
}


// Salva un nuovo blocco senza sovrascrivere i precedenti.
bool salvaMisure()
{
    if (iteration_Number == 0)
        return true;

    if (!memoria.begin("dati", false)) 
        return false; 

    uint8_t nb = memoria.getUChar("nb", 0);

    if (nb >= BLOCCHI_MASSIMI) 
    {
        memoria.end();
        return false;
    }

    String chiave = "b" + String(nb); 

    size_t byte = iteration_Number * sizeof(uint16_t);

    bool ok = memoria.putBytes(
        chiave.c_str(),
        misure,
        byte
    ) == byte; 

    if (ok)
    {
        ok = memoria.putUChar("nb", nb + 1) == sizeof(uint8_t); 
    }

    memoria.end();

    return ok;
}


// Converte e invia le misure.
void invia(const uint16_t* v, size_t n)
{
    for (size_t j = 0; j < n; j++)
    {
        Serial.print(F("Potenza: "));

        if (v[j] == MISURA_NULLA)
        {
            Serial.println(F("null"));
        }
        else
        {
            float potenza = (float)v[j] / 25.0f - 84.0f; 
            Serial.println(potenza, 2); 
        }
    }
}


void scarica()
{
    if (!memoria.begin("dati", false)) 
    {
        Serial.println(F("ERROR: apertura memoria fallita")); 
        return;
    }

    uint8_t nb = memoria.getUChar("nb", 0);

    // Controllo del contatore dei blocchi.
    if (nb > BLOCCHI_MASSIMI) 
    {
        Serial.println(F("ERROR: contatore blocchi corrotto")); 
        memoria.end();
        return;
    }

    if (nb == 0 && iteration_Number == 0)
    {
        memoria.end();
        Serial.println(F("Nessun dato"));
        return;
    }

    Serial.println("Battery" + String(stimaPercentualeBatteria(millis())));

    uint16_t buf[NUMERO_MISURE_MASSIME];

    // Lettura e invio dei blocchi salvati.
    for (uint8_t i = 0; i < nb; i++)
    {
        String chiave = "b" + String(i);

        size_t letti = memoria.getBytes(
            chiave.c_str(),
            buf,
            sizeof(buf)
        );

        // Non proseguire se un blocco è danneggiato.
        if (letti == 0 ||
            letti > sizeof(buf) ||
            letti % sizeof(uint16_t) != 0) 
        {
            Serial.println(
                "ERROR: blocco " + String(i) + " mancante o corrotto"
            );

            memoria.end();
            return; 
        }

        invia(buf, letti / sizeof(uint16_t));
    }

    // Invio delle misure ancora presenti in RAM.
    invia(misure, iteration_Number);

    Serial.println(F("END"));
    Serial.flush();

    // Attesa conferma del PC.
    if (aspetta("Ok", TIME_OUT_CONFERMA))
    {
        // Cancellazione solo dopo la conferma.
        bool cancellato = memoria.clear(); 

        if (cancellato)
        {
            iteration_Number = 0;
        }
        else
        {
            Serial.println(F("ERROR: cancellazione memoria fallita")); 
        }
    }

    memoria.end();
}


// Stima batteria basata sul tempo dall'avvio.
unsigned long stimaPercentualeBatteria(unsigned long tempoTrascorsoMs)
{
    if (tempoTrascorsoMs >= DURATA_BATTERIA)
        return 0;

    uint64_t residuo = (uint64_t)DURATA_BATTERIA
                     - tempoTrascorsoMs; 

    return (unsigned long)(
        (residuo * 100ULL) / DURATA_BATTERIA
    ); 
}


// Restituisce la sentinella se il sensore non rileva segnale.
uint16_t leggi(uint8_t pin)
{
    uint32_t mV = analogReadMilliVolts(pin);
    if (mV <= SOGLIA_NULLA) return MISURA_NULLA;   
    return (uint16_t)mV;                           
}
