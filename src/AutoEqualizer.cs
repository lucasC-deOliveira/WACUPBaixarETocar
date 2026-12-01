using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Storage.Streams;
using System.Web.Script.Serialization;
using Windows.AI.MachineLearning;

internal sealed class AutoEqualizer : IDisposable
{
    private const string ModelResource = "WACUP.DiscogsEffNet.v1.Model";
    private const string LabelsResource = "WACUP.DiscogsEffNet.v1.Labels";
    private const string ModelName = "discogs-effnet-bsdynamic-1.onnx";
    private const string LabelsName = "discogs-effnet-bsdynamic-1.json";
    private const string ModelHash = "A280825B334797CF677939DB8CD5762C0392AEDD0CA6415DBC1CD083F045E43C";
    private const string LabelsHash = "1E140159496F7F932E4267B478E246BD60FBD526A7A67D3E12684A2978916420";
    private static readonly string ModelFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WACUPBaixarETocar", "Modelos");
    private static readonly string PresetPath = Path.Combine(Path.GetDirectoryName(ModelFolder), "EQPresets.json");
    private const string DefaultPresets = @"{
  ""Rock"": { ""PreampDb"": -4, ""BandsDb"": [2, 2, 1, 0, -1, 1, 2, 2, 1, 1] },
  ""Eletronica"": { ""PreampDb"": -4, ""BandsDb"": [3, 2, 1, 0, -1, -1, 0, 1, 2, 2] },
  ""Pop"": { ""PreampDb"": -4, ""BandsDb"": [1, 1, 0, -1, 0, 1, 2, 2, 1, 0] }
}";
    private static readonly double[,] Filters = CreateFilters();
    private static readonly double[] Window = Enumerable.Range(0, 512).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / 511)).ToArray();

    private readonly string tools;
    private readonly string configuredModel;
    private readonly Action<string> log;
    private readonly Dictionary<string, string> genres = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly object analysisLock = new object();
    private LearningModel model;
    private LearningModelSession session;
    private string[] labels;
    private bool warned;
    private Dictionary<string, Preset> presets;

    public sealed class Preset
    {
        public double PreampDb { get; set; }
        public double[] BandsDb { get; set; }
    }

    internal static string GetPresetFile()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PresetPath));
        if (!File.Exists(PresetPath)) File.WriteAllText(PresetPath, DefaultPresets, new UTF8Encoding(false));
        else
        {
            string existing = File.ReadAllText(PresetPath);
            string updated = AddPopPreset(existing);
            if (updated != existing) File.WriteAllText(PresetPath, updated, new UTF8Encoding(false));
        }
        return PresetPath;
    }

    internal Preset GetPreset(string profile)
    {
        if (presets == null)
        {
            try { presets = ParsePresets(File.ReadAllText(GetPresetFile())); }
            catch (Exception error)
            {
                log("Configuração do EQ inválida ou indisponível. Usando os presets padrão. " + error.Message);
                presets = ParsePresets(DefaultPresets);
            }
        }
        return presets[profile == "Eletrônica" ? "Eletronica" : profile];
    }

    private static string AddPopPreset(string existing)
    {
        try
        {
            var serializer = new JavaScriptSerializer();
            var saved = serializer.Deserialize<Dictionary<string, Preset>>(existing);
            if (saved == null || saved.ContainsKey("Pop")) return existing;
            var values = ParsePresets(existing);
            int end = existing.LastIndexOf('}');
            return existing.Substring(0, end).TrimEnd() + "," + Environment.NewLine +
                "  \"Pop\": " + serializer.Serialize(values["Pop"]) + Environment.NewLine + "}" + Environment.NewLine;
        }
        catch (ArgumentException) { return existing; }
        catch (InvalidOperationException) { return existing; }
        catch (InvalidDataException) { return existing; }
    }

    private static Dictionary<string, Preset> ParsePresets(string json)
    {
        var values = new JavaScriptSerializer().Deserialize<Dictionary<string, Preset>>(json);
        if (values != null && !values.ContainsKey("Pop"))
            values["Pop"] = new JavaScriptSerializer().Deserialize<Dictionary<string, Preset>>(DefaultPresets)["Pop"];
        foreach (string name in new[] { "Rock", "Eletronica", "Pop" })
        {
            Preset value;
            if (values == null || !values.TryGetValue(name, out value) || value == null ||
                value.BandsDb == null || value.BandsDb.Length != 10 ||
                value.BandsDb.Any(db => Double.IsNaN(db) || db < -12 || db > 12) ||
                Double.IsNaN(value.PreampDb) || value.PreampDb < -18 || value.PreampDb > 0)
                throw new InvalidDataException("Confira os valores em dB e as 10 bandas de " + name + ".");
        }
        return values;
    }

    internal AutoEqualizer(string tools, Action<string> log, string configuredModel)
    {
        this.tools = tools;
        this.configuredModel = configuredModel;
        this.log = log;
    }

    internal static bool Bundled
    {
        get
        {
            var assembly = typeof(AutoEqualizer).Assembly;
            return assembly.GetManifestResourceInfo(ModelResource) != null &&
                   assembly.GetManifestResourceInfo(LabelsResource) != null;
        }
    }

    internal static bool Installed
    {
        get { return Bundled || (File.Exists(Path.Combine(ModelFolder, ModelName)) && File.Exists(Path.Combine(ModelFolder, LabelsName))); }
    }

    internal static bool HasModelFiles(string path)
    {
        return !String.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path) && File.Exists(path) &&
            File.Exists(Path.Combine(Path.GetDirectoryName(path), LabelsName));
    }

    private string ResolveModelPath()
    {
        string local = Path.Combine(ModelFolder, ModelName);
        if (HasModelFiles(local)) return local;
        return HasModelFiles(configuredModel) ? configuredModel : null;
    }

    internal static void ImportModel(string selected)
    {
        var labelsPath = Path.Combine(Path.GetDirectoryName(selected), LabelsName);
        byte[] weights = ReadModelFile(selected);
        byte[] metadata = ReadLabelFile(labelsPath);
        ParseLabels(Encoding.UTF8.GetString(metadata));

        Directory.CreateDirectory(ModelFolder);
        var modelFile = Path.Combine(ModelFolder, ModelName);
        var metadataFile = Path.Combine(ModelFolder, LabelsName);
        File.WriteAllBytes(metadataFile, metadata);
        File.WriteAllBytes(modelFile, weights);
    }

    private static byte[] ReadModelFile(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != 18027718)
            throw new InvalidDataException("O arquivo não é o Discogs-EffNet v1 esperado.");
        byte[] bytes = File.ReadAllBytes(path);
        using (var sha = SHA256.Create())
            if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") != ModelHash)
                throw new InvalidDataException("O SHA-256 difere da versão fixada do Discogs-EffNet.");
        return bytes;
    }

    private static byte[] ReadLabelFile(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        using (var sha = SHA256.Create())
            if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") != LabelsHash)
                throw new InvalidDataException("O SHA-256 dos metadados difere do Discogs-EffNet v1 fixado.");
        return bytes;
    }

    private void OpenModel()
    {
        if (Bundled)
        {
            var assembly = typeof(AutoEqualizer).Assembly;
            using (var stream = assembly.GetManifestResourceStream(LabelsResource))
            using (var reader = new StreamReader(stream))
                labels = ParseLabels(reader.ReadToEnd());
            using (var stream = assembly.GetManifestResourceStream(ModelResource))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                model = LoadModelBytes(memory.ToArray());
            }
        }
        else
        {
            var path = ResolveModelPath();
            labels = ParseLabels(Encoding.UTF8.GetString(ReadLabelFile(Path.Combine(Path.GetDirectoryName(path), LabelsName))));
            model = LoadModelBytes(ReadModelFile(path));
        }
        session = new LearningModelSession(model, new LearningModelDevice(LearningModelDeviceKind.Cpu));
    }

    private static LearningModel LoadModelBytes(byte[] bytes)
    {
        using (var stream = new InMemoryRandomAccessStream())
        {
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(bytes);
                writer.StoreAsync().AsTask().GetAwaiter().GetResult();
                writer.DetachStream();
            }
            stream.Seek(0);
            return LearningModel.LoadFromStream(RandomAccessStreamReference.CreateFromStream(stream));
        }
    }

    internal string Classify(string file)
    {
        lock (analysisLock)
        {
            string result;
            if (genres.TryGetValue(file, out result)) return result;
            try
            {
                var metadata = Encoding.UTF8.GetString(ReadTool("ffprobe.exe",
                    "-v error -show_entries format=duration:format_tags=genre -of default=nw=1 " + DownloadQueue.Quote(file)));
                var tag = Regex.Match(metadata, @"^TAG:genre=(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                result = GuessTag(tag.Success ? tag.Groups[1].Value.Trim() : null);
                if (result != null) return genres[file] = result;

                if (!Bundled && ResolveModelPath() == null)
                {
                    Warn("EQ automático: modelo ausente nesta edição. Importe a versão v1 para analisar o áudio. As tags continuam disponíveis.");
                    return genres[file] = "";
                }
                double duration;
                var seconds = Regex.Match(metadata, @"^duration=([0-9.]+)", RegexOptions.Multiline);
                string seek = seconds.Success && Double.TryParse(seconds.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out duration) && duration > 25
                    ? " -ss " + Math.Min(30, duration * 0.30).ToString("0.0", CultureInfo.InvariantCulture) : "";
                var pcm = ReadTool("ffmpeg.exe", "-v error -nostdin" + seek + " -i " + DownloadQueue.Quote(file) +
                                   " -map 0:a:0 -t 8 -ac 1 -ar 16000 -f f32le pipe:1");
                var samples = new float[pcm.Length / 4];
                System.Buffer.BlockCopy(pcm, 0, samples, 0, samples.Length * 4);
                result = Infer(samples);
            }
            catch (Exception error)
            {
                Warn("EQ automático indisponível: " + error.Message);
                result = "";
            }
            return genres[file] = result ?? "";
        }
    }

    private void Warn(string message)
    {
        if (warned) return;
        warned = true;
        log(message);
    }

    private byte[] ReadTool(string executable, string arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(tools, executable), arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        using (var process = Process.Start(info))
        using (var data = new MemoryStream())
        {
            var stdout = process.StandardOutput.BaseStream.CopyToAsync(data);
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(8000))
            {
                if (!process.HasExited) process.Kill();
                throw new TimeoutException("O analisador demorou para responder.");
            }
            stdout.GetAwaiter().GetResult();
            if (process.ExitCode != 0) throw new InvalidOperationException(stderr.GetAwaiter().GetResult().Trim());
            return data.ToArray();
        }
    }

    internal static string GuessTag(string tag)
    {
        if (String.IsNullOrWhiteSpace(tag) || Regex.IsMatch(tag, @"^(music|música|unknown|other|misc)\s*$", RegexOptions.IgnoreCase)) return null;
        bool rock = Regex.IsMatch(tag, @"\b(rock|metal|punk|grunge|emo|hardcore punk|metalcore)\b", RegexOptions.IgnoreCase);
        bool electronic = Regex.IsMatch(tag, @"\b(electronic[as]?|eletr[oô]nic[oa]s?|electronica|edm|techno|house|trance|dubstep|drum\s*(and|&|n)\s*bass|hardstyle|synthpop)\b", RegexOptions.IgnoreCase);
        if (rock && electronic) return "";
        if (rock) return "Rock";
        if (electronic) return "Eletrônica";
        return Regex.IsMatch(tag, @"\bpop\b", RegexOptions.IgnoreCase) ? "Pop" : "";
    }

    private static string[] ParseLabels(string metadata)
    {
        var json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(metadata);
        object modelName, format;
        if (!json.TryGetValue("name", out modelName) || !Object.Equals(modelName, "EffnetDiscogs") ||
            !json.TryGetValue("framework", out format) || !Object.Equals(format, "ONNX"))
            throw new InvalidDataException("Selecione o JSON oficial do Discogs-EffNet ONNX.");
        object version;
        if (!json.TryGetValue("version", out version) || Convert.ToString(version, CultureInfo.InvariantCulture) != "1")
            throw new InvalidDataException("Os metadados precisam corresponder ao Discogs-EffNet v1.");
        object classes;
        if (!json.TryGetValue("classes", out classes)) throw new InvalidDataException("O modelo está sem a lista de estilos.");
        var array = ((System.Collections.IEnumerable)classes).Cast<object>().OfType<string>().ToArray();
        if (array.Length != 400) throw new InvalidDataException("A lista do Discogs-EffNet precisa ter 400 estilos.");
        return array;
    }

    private string Infer(float[] samples)
    {
        const int patchSamples = 512 + 127 * 256;
        if (samples.Length < patchSamples) return "";
        if (session == null) OpenModel();

        var input = model.InputFeatures.OfType<TensorFeatureDescriptor>().Single();
        var output = model.OutputFeatures.OfType<TensorFeatureDescriptor>().Single(x => x.Shape.Last() == labels.Length);
        var shape = input.Shape.ToArray();
        if ((shape.Length != 3 && shape.Length != 4) || shape[shape.Length - 2] != 128 || shape[shape.Length - 1] != 96)
            throw new InvalidDataException("O formato de entrada do modelo não corresponde ao Discogs-EffNet.");
        shape[0] = 1;
        if (shape.Length == 4) shape[1] = 1;
        var probabilities = new float[labels.Length];
        for (int patch = 0; patch < 3; patch++)
        {
            var spec = Spectrogram(samples, (samples.Length - patchSamples) * patch / 2);
            using (var tensor = TensorFloat.CreateFromArray(shape, spec))
            {
                var binding = new LearningModelBinding(session);
                binding.Bind(input.Name, tensor);
                var prediction = session.Evaluate(binding, "genre");
                using (var scores = (TensorFloat)prediction.Outputs[output.Name])
                {
                    var values = scores.GetAsVectorView();
                    for (int i = 0; i < probabilities.Length; i++) probabilities[i] += values[i] / 3f;
                }
            }
        }
        return PickProfile(labels, probabilities);
    }

    internal static string PickProfile(string[] labels, float[] scores)
    {
        float rock = 0, electronic = 0, pop = 0, other = 0;
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i].StartsWith("Rock---", StringComparison.Ordinal)) rock = Math.Max(rock, scores[i]);
            else if (labels[i].StartsWith("Electronic---", StringComparison.Ordinal)) electronic = Math.Max(electronic, scores[i]);
            else if (labels[i].StartsWith("Pop---", StringComparison.Ordinal)) pop = Math.Max(pop, scores[i]);
            else other = Math.Max(other, scores[i]);
        }
        var profiles = new[] {
            new KeyValuePair<string, float>("Rock", rock),
            new KeyValuePair<string, float>("Eletrônica", electronic),
            new KeyValuePair<string, float>("Pop", pop)
        }.OrderByDescending(profile => profile.Value).ToArray();
        if (profiles[0].Value < 0.16f || profiles[0].Value - Math.Max(other, profiles[1].Value) < 0.05f) return "";
        return profiles[0].Key;
    }

    private static double[,] CreateFilters()
    {
        var filters = new double[96, 257];
        double maxMel = 15 + Math.Log(8) / (Math.Log(6.4) / 27);
        var limits = Enumerable.Range(0, 98).Select(i => {
            var mel = maxMel * i / 97;
            return mel < 15 ? mel * 1000 / 15 : 1000 * Math.Exp((mel - 15) * Math.Log(6.4) / 27);
        }).ToArray();
        for (int band = 0; band < 96; band++)
        {
            double left = limits[band], center = limits[band + 1], right = limits[band + 2];
            for (int bin = 0; bin <= 256; bin++)
            {
                double hz = bin * (16000.0 / 512);
                filters[band, bin] = 2 * Math.Max(0, Math.Min((hz - left) / (center - left), (right - hz) / (right - center))) / (right - left);
            }
        }
        return filters;
    }

    internal static float[] Spectrogram(float[] samples, int offset)
    {
        var result = new float[128 * 96];
        var real = new double[512];
        var imaginary = new double[512];
        var power = new double[257];
        for (int frame = 0; frame < 128; frame++)
        {
            for (int i = 0, reversed = 0; i < 512; i++)
            {
                real[reversed] = samples[offset + frame * 256 + i] * Window[i];
                imaginary[reversed] = 0;
                int bit = 256;
                while (bit > 0 && (reversed & bit) != 0) { reversed ^= bit; bit >>= 1; }
                reversed ^= bit;
            }
            for (int size = 2; size <= 512; size *= 2)
                for (int j = 0; j < size / 2; j++)
                {
                    double angle = -2 * Math.PI * j / size;
                    double cosine = Math.Cos(angle), sine = Math.Sin(angle);
                    for (int a = j; a < 512; a += size)
                    {
                        int b = a + size / 2;
                        double re = real[b] * cosine - imaginary[b] * sine;
                        double im = real[b] * sine + imaginary[b] * cosine;
                        real[b] = real[a] - re; imaginary[b] = imaginary[a] - im;
                        real[a] += re; imaginary[a] += im;
                    }
                }
            for (int bin = 0; bin < power.Length; bin++)
                power[bin] = real[bin] * real[bin] + imaginary[bin] * imaginary[bin];
            for (int band = 0; band < 96; band++)
            {
                double sum = 0;
                for (int bin = 0; bin < power.Length; bin++) sum += power[bin] * Filters[band, bin];
                result[frame * 96 + band] = (float)Math.Log10(1 + 10000 * sum);
            }
        }
        return result;
    }

    public void Dispose()
    {
        if (session != null) session.Dispose();
        if (model != null) model.Dispose();
    }
}
