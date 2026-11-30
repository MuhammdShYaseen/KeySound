using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KeySound;

sealed class SoundEngine : IDisposable
{
    const int VK_BACK = 0x08;
    const int VK_RETURN = 0x0D;
    const int VK_SPACE = 0x20;

    readonly MMDevice _device;
    readonly WasapiOut _output;
    readonly MixingSampleProvider _mixer;
    readonly Random _rnd = new();

    readonly float[][] _down, _up, _spaceDown, _spaceUp, _enterDown, _enterUp;

    public float Volume { get; set; } = 0.75f;
    public string DeviceId { get; }

    public SoundEngine(string soundsFolder)
    {
        using (var enumerator = new MMDeviceEnumerator())
            _device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

        DeviceId = _device.ID;

        // Use the device's own sample rate so WASAPI doesn't need to resample
        int rate;
        using (var client = _device.AudioClient)
            rate = client.MixFormat.SampleRate;

        var format = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);

        // Bands: (center Hz, bandwidth Hz, weight). Smaller bandwidth = longer ring.
        _down = Load(soundsFolder, "down", format) ?? Synth(rate, 1,
            new[] { (230.0, 110.0, 1.00), (750.0, 180.0, 0.75), (2200.0, 350.0, 0.55), (5200.0, 900.0, 0.30) },
            lengthMs: 45, peak: 0.80, rattleMs: 3.5, rattleLevel: 0.35);

        _up = Load(soundsFolder, "up", format) ?? Synth(rate, 2,
            new[] { (420.0, 200.0, 0.45), (1300.0, 300.0, 0.70), (3200.0, 500.0, 0.60), (6500.0, 1200.0, 0.30) },
            lengthMs: 30, peak: 0.35, rattleMs: 0, rattleLevel: 0);

        _spaceDown = Load(soundsFolder, "space_down", format) ?? Synth(rate, 3,
            new[] { (140.0, 60.0, 1.00), (480.0, 140.0, 0.80), (1600.0, 300.0, 0.50), (4200.0, 900.0, 0.25) },
            lengthMs: 75, peak: 0.85, rattleMs: 7, rattleLevel: 0.50);

        _spaceUp = Load(soundsFolder, "space_up", format) ?? Synth(rate, 4,
            new[] { (260.0, 140.0, 0.60), (900.0, 250.0, 0.70), (2600.0, 450.0, 0.50), (5500.0, 1100.0, 0.25) },
            lengthMs: 50, peak: 0.40, rattleMs: 5, rattleLevel: 0.30);

        _enterDown = Load(soundsFolder, "enter_down", format) ?? Synth(rate, 5,
            new[] { (180.0, 80.0, 1.00), (600.0, 160.0, 0.80), (1900.0, 320.0, 0.50), (4600.0, 900.0, 0.28) },
            lengthMs: 60, peak: 0.80, rattleMs: 5, rattleLevel: 0.45);

        _enterUp = Load(soundsFolder, "enter_up", format) ?? Synth(rate, 6,
            new[] { (340.0, 170.0, 0.50), (1100.0, 280.0, 0.70), (2900.0, 480.0, 0.55), (6000.0, 1100.0, 0.28) },
            lengthMs: 40, peak: 0.38, rattleMs: 4, rattleLevel: 0.25);

        // ReadFully = true keeps the stream alive with silence -> no start-up delay per key
        _mixer = new MixingSampleProvider(format) { ReadFully = true };

        _output = new WasapiOut(_device, AudioClientShareMode.Shared, true, 15);
        _output.Init(_mixer);
        _output.Play();
    }

    // Returns the current default output device ID, or null if there is none
    public static string GetDefaultDeviceId()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.ID;
        }
        catch
        {
            return null;
        }
    }

    public void Play(int vk, bool isDown)
    {
        float[][] set = vk switch
        {
            VK_SPACE => isDown ? _spaceDown : _spaceUp,
            VK_RETURN or VK_BACK => isDown ? _enterDown : _enterUp,
            _ => isDown ? _down : _up
        };

        var clip = set[_rnd.Next(set.Length)];
        float gain = Volume * (0.9f + (float)_rnd.NextDouble() * 0.2f); // ±10% per stroke
        _mixer.AddMixerInput(new ClipProvider(clip, _mixer.WaveFormat, gain));
    }

    // Loads Sounds\{name}*.wav  (e.g. down.wav, down2.wav, down3.wav ...) as variants
    static float[][] Load(string folder, string name, WaveFormat format)
    {
        if (!Directory.Exists(folder)) return null;

        var files = Directory.GetFiles(folder, name + "*.wav");
        if (files.Length == 0) return null;

        try
        {
            return files.Select(f => ReadAll(f, format)).ToArray();
        }
        catch
        {
            return null; // bad file -> fall back to synthesized sound
        }
    }

    static float[] ReadAll(string file, WaveFormat format)
    {
        using var reader = new AudioFileReader(file);
        ISampleProvider sp = reader;

        if (sp.WaveFormat.Channels == 1)
            sp = new MonoToStereoSampleProvider(sp);
        else if (sp.WaveFormat.Channels != 2)
            throw new InvalidDataException("Only mono or stereo files are supported.");

        if (sp.WaveFormat.SampleRate != format.SampleRate)
            sp = new WdlResamplingSampleProvider(sp, format.SampleRate);

        var list = new List<float>();
        var buffer = new float[format.SampleRate * 2];
        int read;
        while ((read = sp.Read(buffer, 0, buffer.Length)) > 0)
            for (int i = 0; i < read; i++) list.Add(buffer[i]);

        // Trim leading silence (biggest source of perceived latency in sound packs)
        int start = 0;
        while (start < list.Count && Math.Abs(list[start]) < 0.01f) start++;
        start -= start % 2; // keep stereo frames aligned

        return list.Skip(start).ToArray();
    }

    // Modal synthesis: a short noise "hit" excites several resonant bands
    // (low thock, plastic case, keycap, high click), like a real key bottoming out.
    static float[][] Synth(int rate, int seed, (double Hz, double Bw, double Weight)[] bands,
                           double lengthMs, double peak, double rattleMs, double rattleLevel, int variants = 8)
    {
        var rnd = new Random(seed);
        int frames = (int)(rate * lengthMs / 1000);
        var result = new float[variants][];

        for (int v = 0; v < variants; v++)
        {
            double pitch = 1 + (rnd.NextDouble() - 0.5) * 0.10; // ±5% so keys don't sound identical

            // Excitation: main hit + optional weaker second hit (keycap / stabilizer rattle)
            var excite = new double[frames];
            AddBurst(excite, rate, 0, 1.0, rnd);
            if (rattleLevel > 0)
            {
                double at = rattleMs * (0.8 + rnd.NextDouble() * 0.4);
                AddBurst(excite, rate, at, rattleLevel * (0.7 + rnd.NextDouble() * 0.6), rnd);
            }

            var mix = new double[frames];
            foreach (var b in bands)
            {
                var band = Resonate(excite, rate, b.Hz * pitch, b.Bw);
                Normalize(band, b.Weight * (0.8 + rnd.NextDouble() * 0.4));
                for (int i = 0; i < frames; i++) mix[i] += band[i];
            }

            // 3 ms fade-out to avoid a click at the end
            int fade = (int)(rate * 0.003);
            for (int i = 0; i < fade; i++)
                mix[frames - 1 - i] *= (double)i / fade;

            Normalize(mix, peak);

            var data = new float[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                data[2 * i] = (float)mix[i];
                data[2 * i + 1] = (float)mix[i];
            }
            result[v] = data;
        }
        return result;
    }

    // Short noise burst: ~4 ms long, 0.6 ms decay
    static void AddBurst(double[] buffer, int rate, double atMs, double level, Random rnd)
    {
        int start = (int)(rate * atMs / 1000);
        int length = (int)(rate * 0.004);
        double tau = rate * 0.0006;

        for (int i = 0; i < length && start + i < buffer.Length; i++)
            buffer[start + i] += level * (rnd.NextDouble() * 2 - 1) * Math.Exp(-i / tau);
    }

    // Two-pole resonant band-pass filter (zeros at DC and Nyquist)
    static double[] Resonate(double[] x, int rate, double hz, double bandwidth)
    {
        double r = Math.Exp(-Math.PI * bandwidth / rate);
        double a1 = 2 * r * Math.Cos(2 * Math.PI * hz / rate);
        double a2 = -r * r;

        var y = new double[x.Length];
        double y1 = 0, y2 = 0, x1 = 0, x2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double yn = x[i] - x2 + a1 * y1 + a2 * y2;
            y[i] = yn;
            y2 = y1; y1 = yn;
            x2 = x1; x1 = x[i];
        }
        return y;
    }

    static void Normalize(double[] data, double targetPeak)
    {
        double max = 0;
        foreach (var s in data) max = Math.Max(max, Math.Abs(s));
        if (max < 1e-12) return;

        double k = targetPeak / max;
        for (int i = 0; i < data.Length; i++) data[i] *= k;
    }

    public void Dispose()
    {
        _output.Stop();
        _output.Dispose();
        _device.Dispose();
    }
}

sealed class ClipProvider : ISampleProvider
{
    readonly float[] _data;
    readonly float _gain;
    int _position;

    public WaveFormat WaveFormat { get; }

    public ClipProvider(float[] data, WaveFormat format, float gain)
    {
        _data = data;
        WaveFormat = format;
        _gain = gain;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int n = Math.Min(count, _data.Length - _position);
        for (int i = 0; i < n; i++)
            buffer[offset + i] = _data[_position + i] * _gain;
        _position += n;
        return n; // returning < count tells the mixer this clip is finished
    }
}