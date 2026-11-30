using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KeySound;

sealed class SoundEngine : IDisposable
{
    const int VK_BACK = 0x08;
    const int VK_RETURN = 0x0D;
    const int VK_SPACE = 0x20;

    readonly WasapiOut _output;
    readonly MixingSampleProvider _mixer;
    readonly Random _rnd = new();

    readonly float[][] _down, _up, _spaceDown, _spaceUp, _enterDown, _enterUp;

    public float Volume { get; set; } = 0.75f;

    public SoundEngine(string soundsFolder)
    {
        // Use the device's own sample rate so WASAPI doesn't need to resample
        int rate;
        using (var enumerator = new MMDeviceEnumerator())
        using (var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
        using (var client = device.AudioClient)
            rate = client.MixFormat.SampleRate;

        var format = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);

        _down = Load(soundsFolder, "down", format) ?? Synth(rate, 220, 3200, 60, 0.50f);
        _up = Load(soundsFolder, "up", format) ?? Synth(rate, 320, 4200, 40, 0.25f);
        _spaceDown = Load(soundsFolder, "space_down", format) ?? Synth(rate, 140, 2200, 90, 0.60f);
        _spaceUp = Load(soundsFolder, "space_up", format) ?? Synth(rate, 200, 3000, 60, 0.30f);
        _enterDown = Load(soundsFolder, "enter_down", format) ?? Synth(rate, 170, 2600, 80, 0.55f);
        _enterUp = Load(soundsFolder, "enter_up", format) ?? Synth(rate, 260, 3500, 50, 0.28f);

        // ReadFully = true keeps the stream alive with silence -> no start-up delay per key
        _mixer = new MixingSampleProvider(format) { ReadFully = true };

        _output = new WasapiOut(AudioClientShareMode.Shared, true, 15);
        _output.Init(_mixer);
        _output.Play();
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
        _mixer.AddMixerInput(new ClipProvider(clip, _mixer.WaveFormat, Volume));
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

    // Procedural mechanical key sound: sharp click + high ping + low "thock" body
    static float[][] Synth(int rate, double bodyHz, double clickHz, double ms, float gain, int variants = 5)
    {
        var rnd = new Random((int)(bodyHz * 1000 + clickHz));
        var result = new float[variants][];

        for (int v = 0; v < variants; v++)
        {
            double jitter = 1 + (rnd.NextDouble() - 0.5) * 0.12; // ±6% so keys don't sound identical
            double body = bodyHz * jitter;
            double click = clickHz * jitter;

            int frames = (int)(rate * ms / 1000);
            var data = new float[frames * 2];

            for (int i = 0; i < frames; i++)
            {
                double t = (double)i / rate;
                double noise = (rnd.NextDouble() * 2 - 1) * Math.Exp(-t / 0.0012);
                double ping = Math.Sin(2 * Math.PI * click * t) * Math.Exp(-t / 0.005);
                double thock = Math.Sin(2 * Math.PI * body * t) * Math.Exp(-t / 0.020);
                double fade = Math.Min(1.0, (frames - i) / (rate * 0.003)); // 3 ms fade-out

                float s = (float)((0.45 * noise + 0.30 * ping + 0.60 * thock) * gain * fade);
                data[2 * i] = s;
                data[2 * i + 1] = s;
            }
            result[v] = data;
        }
        return result;
    }

    public void Dispose()
    {
        _output.Stop();
        _output.Dispose();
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