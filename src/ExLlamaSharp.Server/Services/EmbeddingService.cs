using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ExLlamaSharp.Server.Services;

/// <summary>
/// Sentence embeddings: ONNX MiniLM (dim 384) when a model is present; deterministic hash for mock/tests.
/// </summary>
public sealed class EmbeddingService : IDisposable
{
    public const int Dimensions = 384;

    private readonly ILogger<EmbeddingService> _logger;
    private readonly bool _forceMock;
    private readonly object _gate = new();
    private InferenceSession? _session;
    private bool _triedLoad;

    public EmbeddingService(IConfiguration configuration, ILogger<EmbeddingService> logger)
    {
        _logger = logger;
        _forceMock = configuration.GetValue("ExLlamaSharp:ForceMockEngine", false);
    }

    public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Embed(text));
    }

    public Task<IReadOnlyList<float[]>> EmbedBatchAsync(IEnumerable<string> texts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var list = new List<float[]>();
        foreach (var text in texts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            list.Add(Embed(text));
        }

        return Task.FromResult<IReadOnlyList<float[]>>(list);
    }

    public float[] Embed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!_forceMock)
        {
            try
            {
                var onnx = TryOnnx(text);
                if (onnx is not null)
                {
                    return onnx;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ONNX embedding failed; using hash fallback");
            }
        }

        return HashEmbed(text);
    }

    private float[]? TryOnnx(string text)
    {
        var session = EnsureSession();
        if (session is null)
        {
            return null;
        }

        var tokens = Tokenize(text, 128);
        var inputIds = new DenseTensor<long>(new[] { 1, tokens.Length });
        var mask = new DenseTensor<long>(new[] { 1, tokens.Length });
        var types = new DenseTensor<long>(new[] { 1, tokens.Length });
        for (var i = 0; i < tokens.Length; i++)
        {
            inputIds[0, i] = tokens[i];
            mask[0, i] = 1;
        }

        using var results = session.Run(
        [
            NamedOnnxValue.CreateFromTensor("input_ids", inputIds),
            NamedOnnxValue.CreateFromTensor("attention_mask", mask),
            NamedOnnxValue.CreateFromTensor("token_type_ids", types),
        ]);
        var first = results.First().AsTensor<float>();
        var dims = first.Dimensions.ToArray();
        var hidden = dims.Length == 3 ? dims[2] : dims[^1];
        var tokenCount = dims.Length == 3 ? dims[1] : 1;
        var pooled = new float[Dimensions];
        var take = Math.Min(Dimensions, hidden);
        if (dims.Length == 3)
        {
            for (var t = 0; t < tokenCount; t++)
            {
                for (var h = 0; h < take; h++)
                {
                    pooled[h] += first[0, t, h];
                }
            }

            for (var h = 0; h < take; h++)
            {
                pooled[h] /= tokenCount;
            }
        }
        else
        {
            for (var h = 0; h < take; h++)
            {
                pooled[h] = first.GetValue(h);
            }
        }

        return Normalize(pooled);
    }

    private InferenceSession? EnsureSession()
    {
        lock (_gate)
        {
            if (_triedLoad)
            {
                return _session;
            }

            _triedLoad = true;
            var path = FindOnnxPath();
            if (path is null)
            {
                _logger.LogInformation("No MiniLM ONNX at tools/embeddings; embeddings use hash until the model is installed");
                return null;
            }

            try
            {
                _session = new InferenceSession(path);
                _logger.LogInformation("Loaded ONNX embedding model {Path}", path);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not load ONNX embedding model {Path}", path);
            }

            return _session;
        }
    }

    private static string? FindOnnxPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "embeddings", "model.onnx"),
            Path.Combine(AppContext.BaseDirectory, "tools", "embeddings", "model.onnx"),
        };
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
        {
            candidates =
            [
                .. candidates,
                Path.Combine(dir, "tools", "embeddings", "model.onnx"),
            ];
            dir = Directory.GetParent(dir)?.FullName ?? "";
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private static long[] Tokenize(string text, int max)
    {
        var ids = new List<long> { 101 };
        foreach (var word in text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var hash = 0;
            foreach (var c in word)
            {
                hash = (hash * 31) + c;
            }

            ids.Add(Math.Abs(hash) % 30000 + 1000);
            if (ids.Count >= max - 1)
            {
                break;
            }
        }

        ids.Add(102);
        return ids.ToArray();
    }

    private static float[] HashEmbed(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        var vector = new float[Dimensions];
        var seed = BitConverter.ToUInt64(hash, 0);
        for (var i = 0; i < Dimensions; i++)
        {
            seed = seed * 6364136223846793005UL + 1UL;
            var bits = (uint)(seed >> 33);
            vector[i] = (bits / (float)uint.MaxValue) * 2f - 1f;
        }

        for (var i = 0; i < text.Length; i++)
        {
            vector[i % Dimensions] += (text[i] % 97) / 97f * 0.01f;
        }

        return Normalize(vector);
    }

    private static float[] Normalize(float[] vector)
    {
        double sum = 0;
        for (var i = 0; i < vector.Length; i++)
        {
            sum += vector[i] * vector[i];
        }

        var norm = Math.Sqrt(sum);
        if (norm > 1e-12)
        {
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] = (float)(vector[i] / norm);
            }
        }

        return vector;
    }

    public void Dispose() => _session?.Dispose();
}
