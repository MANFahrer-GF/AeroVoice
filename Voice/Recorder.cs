using System.Linq;
using System.Collections.Generic;
using System.Runtime.Versioning;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace GsxVoice.Voice;

/// <summary>
/// Nimmt auf, solange die Sprechtaste gehalten wird.
///
/// Das ist der entscheidende Vorteil der Sprechtaste gegenueber dauerndem
/// Zuhoeren: es gibt einen klaren Anfang und ein klares Ende. Damit braucht es
/// keine Erkennung von Sprechpausen, keine Schwellwerte, kein Raten -- was
/// zwischen Druecken und Loslassen liegt, ist die Ansage, alles andere nicht.
///
/// Das Mikrofon ist frei waehlbar. Genau das ging mit der Windows-Erkennung
/// nicht: die lauscht immer am Standardgeraet fuer Kommunikation, und wer wie
/// im Cockpit mehrere Mikrofone hat, kann ihr nicht sagen, welches gemeint ist.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Recorder : IDisposable
{
    /// <summary>Whisper erwartet 16 kHz, ein Kanal.</summary>
    public const int TargetRate = 16000;

    private readonly Action<string> _log;
    private readonly List<float> _samples = [];
    private readonly object _lock = new();

    private WasapiCapture? _capture;
    private MMDevice? _device;

    /// <summary>Aktueller Pegel, 0 bis 1 -- fuer die Anzeige.</summary>
    public double Level { get; private set; }

    public string DeviceName { get; private set; } = "";
    public bool IsRunning => _capture is not null;

    /// <summary>Wird gerade fuer eine Ansage mitgeschnitten?</summary>
    public bool IsCollecting { get; private set; }

    public Recorder(Action<string> log) => _log = log;

    /// <summary>Alle aktiven Aufnahmegeraete, in stabiler Reihenfolge.</summary>
    public static IReadOnlyList<MMDevice> List()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();

            return enumerator
                .EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                .OrderBy(d => d.FriendlyName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static MMDevice? Default()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Beginnt zu lauschen. Aufgezeichnet wird erst ab <see cref="BeginPhrase"/>.</summary>
    public bool Start(MMDevice? device = null)
    {
        Stop();

        try
        {
            _device = device ?? Default();

            if (_device is null)
            {
                _log("No recording device found.");
                return false;
            }

            DeviceName = _device.FriendlyName;

            var capture = new WasapiCapture(_device);
            capture.DataAvailable += OnData;

            capture.RecordingStopped += (_, args) =>
            {
                if (args.Exception is not null)
                    _log($"Recording stopped: {args.Exception.Message}");
            };

            capture.StartRecording();
            _capture = capture;

            _log($"Microphone active: {DeviceName} " +
                 $"({capture.WaveFormat.SampleRate} Hz, {capture.WaveFormat.Channels} Kanal/Kanaele)");
            return true;
        }
        catch (Exception ex)
        {
            _log($"Could not open microphone ({DeviceName}): {ex.Message}. " +
                 "Bei 'Zugriff verweigert' in Windows unter Datenschutz und Sicherheit > " +
                 "Mikrofon den Zugriff fuer Apps UND fuer Desktop-Apps einschalten.");
            return false;
        }
    }

    /// <summary>Ab jetzt mitschneiden.</summary>
    public void BeginPhrase()
    {
        lock (_lock)
        {
            _samples.Clear();
            IsCollecting = true;
        }
    }

    /// <summary>
    /// Mitschnitt beenden und zurueckgeben, auf 16 kHz Mono gebracht.
    /// Leer, wenn zu kurz gesprochen wurde.
    /// </summary>
    public float[] EndPhrase()
    {
        lock (_lock)
        {
            IsCollecting = false;

            // Unter einer Viertelsekunde ist es ein Versehen, kein Kommando.
            if (_samples.Count < TargetRate / 4) return [];

            var result = _samples.ToArray();
            _samples.Clear();
            return result;
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        try
        {
            var format = _capture?.WaveFormat;
            if (format is null || e.BytesRecorded == 0) return;

            var mono = ToMono(e.Buffer, e.BytesRecorded, format);
            if (mono.Length == 0) return;

            var peak = 0.0;
            foreach (var value in mono)
            {
                var abs = Math.Abs(value);
                if (abs > peak) peak = abs;
            }

            Level = peak > Level ? peak : Level * 0.7 + peak * 0.3;

            lock (_lock)
            {
                if (!IsCollecting) return;

                // Erst hier auf 16 kHz bringen -- so wandert nur das, was
                // wirklich gebraucht wird, durch die Rechnung.
                foreach (var value in Resample(mono, format.SampleRate))
                    _samples.Add(value);

                // Ein Sicherheitsnetz gegen eine klemmende Taste: mehr als eine
                // halbe Minute ist keine Ansage mehr.
                if (_samples.Count > TargetRate * 30) IsCollecting = false;
            }
        }
        catch (Exception)
        {
            // Ein verpasster Block ist bedeutungslos.
        }
    }

    /// <summary>Macht aus dem Geraeteformat einen Kanal mit Gleitkommawerten.</summary>
    private static float[] ToMono(byte[] buffer, int count, WaveFormat format)
    {
        var channels = Math.Max(1, format.Channels);

        if (format is { BitsPerSample: 32, Encoding: WaveFormatEncoding.IeeeFloat })
        {
            var frames = count / (4 * channels);
            var result = new float[frames];

            for (var frame = 0; frame < frames; frame++)
            {
                var sum = 0f;
                for (var channel = 0; channel < channels; channel++)
                    sum += BitConverter.ToSingle(buffer, (frame * channels + channel) * 4);

                result[frame] = sum / channels;
            }

            return result;
        }

        if (format.BitsPerSample == 16)
        {
            var frames = count / (2 * channels);
            var result = new float[frames];

            for (var frame = 0; frame < frames; frame++)
            {
                var sum = 0f;
                for (var channel = 0; channel < channels; channel++)
                    sum += BitConverter.ToInt16(buffer, (frame * channels + channel) * 2) / 32768f;

                result[frame] = sum / channels;
            }

            return result;
        }

        return [];
    }

    /// <summary>
    /// Bringt das Signal auf 16 kHz. Lineare Zwischenwerte reichen dafuer
    /// voellig -- Sprache hat oberhalb von 8 kHz nichts mehr, was fuer das
    /// Verstehen zaehlt.
    /// </summary>
    private static float[] Resample(float[] input, int sourceRate)
    {
        if (sourceRate == TargetRate) return input;
        if (input.Length == 0 || sourceRate <= 0) return [];

        var ratio = (double)TargetRate / sourceRate;
        var length = (int)(input.Length * ratio);
        var result = new float[Math.Max(1, length)];

        for (var i = 0; i < result.Length; i++)
        {
            var position = i / ratio;
            var index = (int)position;
            var fraction = position - index;

            var a = input[Math.Min(index, input.Length - 1)];
            var b = input[Math.Min(index + 1, input.Length - 1)];

            result[i] = (float)(a + (b - a) * fraction);
        }

        return result;
    }

    public void Stop()
    {
        try { _capture?.StopRecording(); } catch (Exception) { /* egal */ }

        _capture?.Dispose();
        _capture = null;

        _device?.Dispose();
        _device = null;

        Level = 0;
        IsCollecting = false;
    }

    public void Dispose() => Stop();
}
