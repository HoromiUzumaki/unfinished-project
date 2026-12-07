using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.IO;
using System.Text.Json;

namespace IrohaBuilder.Services;

public sealed record AlignedKana(
    int Index,
    string Kana,
    double StartSeconds,
    double EndSeconds,
    double Confidence,
    string Status);

public sealed class JapaneseCtcAligner : IDisposable
{
    private readonly InferenceSession _session;
    private readonly Dictionary<string, int> _vocab;
    private readonly int _blankId;

    public JapaneseCtcAligner(string modelPath, string vocabPath, int blankId = 0)
    {
        if (!File.Exists(modelPath))
            throw new FileNotFoundException("Не найдена ONNX-модель японского выравнивателя.", modelPath);
        if (!File.Exists(vocabPath))
            throw new FileNotFoundException("Не найден vocab.json.", vocabPath);

        _vocab = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(vocabPath))
                 ?? throw new InvalidDataException("Не удалось прочитать vocab.json.");

        _blankId = blankId;
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount - 1)
        };
        _session = new InferenceSession(modelPath, options);
    }

    public Task<IReadOnlyList<AlignedKana>> AlignAsync(
        float[] audio16kMono,
        string expectedKana,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Align(audio16kMono, expectedKana, cancellationToken), cancellationToken);
    }

    private IReadOnlyList<AlignedKana> Align(
        float[] audio,
        string expectedKana,
        CancellationToken cancellationToken)
    {
        if (audio.Length < 400)
            throw new ArgumentException("Запись слишком короткая для анализа.");
        if (string.IsNullOrWhiteSpace(expectedKana))
            throw new ArgumentException("Не задана ожидаемая последовательность кан.");

        // Wav2Vec2 expects zero-mean / unit-variance normalized waveform.
        double mean = audio.Average(x => (double)x);
        double variance = 0;
        foreach (float x in audio)
        {
            double d = x - mean;
            variance += d * d;
        }
        double std = Math.Sqrt(variance / audio.Length);
        if (std < 1e-7)
            throw new InvalidDataException("Аудио практически не содержит сигнала.");

        float[] normalized = new float[audio.Length];
        for (int i = 0; i < audio.Length; i++)
            normalized[i] = (float)((audio[i] - mean) / Math.Max(std, 1e-7));

        var input = new DenseTensor<float>(normalized, new[] { 1, normalized.Length });
        string inputName = _session.InputMetadata.Keys.First();
        using var results = _session.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(inputName, input)
        });

        cancellationToken.ThrowIfCancellationRequested();

        var output = results.First(x => x.Name == "logits").AsTensor<float>();
        if (output.Rank != 3)
            throw new InvalidDataException($"Неожиданная форма выхода модели: rank={output.Rank}");

        int frames = output.Dimensions[1];
        int vocabSize = output.Dimensions[2];
        if (frames < 2)
            throw new InvalidDataException("Модель вернула слишком мало кадров.");

        var targets = new List<(string Kana, int Id)>();
        foreach (char ch in expectedKana.Where(c => !char.IsWhiteSpace(c) && c != '、' && c != '。'))
        {
            string key = ch.ToString();
            if (!_vocab.TryGetValue(key, out int id))
                throw new InvalidDataException($"Символ «{key}» отсутствует в словаре модели.");
            if (id < 0 || id >= vocabSize)
                throw new InvalidDataException($"ID токена «{key}» вне диапазона модели.");
            targets.Add((key, id));
        }

        if (targets.Count == 0)
            throw new ArgumentException("В последовательности нет символов каны.");

        // CTC expanded target: blank, token, blank, token, ..., blank.
        int states = targets.Count * 2 + 1;
        int[] stateToken = new int[states];
        for (int s = 0; s < states; s++)
            stateToken[s] = (s % 2 == 0) ? _blankId : targets[s / 2].Id;

        // Compute log-softmax once per frame. Recomputing it for every CTC state
        // would be unnecessarily expensive for a 3003-token Japanese vocabulary.
        var emissions = new double[frames, states];
        for (int t = 0; t < frames; t++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double max = double.NegativeInfinity;
            for (int v = 0; v < vocabSize; v++)
                max = Math.Max(max, output[0, t, v]);

            double sum = 0;
            for (int v = 0; v < vocabSize; v++)
                sum += Math.Exp(output[0, t, v] - max);
            double logDenominator = max + Math.Log(sum);

            for (int st = 0; st < states; st++)
                emissions[t, st] = output[0, t, stateToken[st]] - logDenominator;
        }

        const double NegInf = -1e30;
        var previous = new double[states];
        var current = new double[states];
        var back = new short[frames, states];

        for (int s = 0; s < states; s++) previous[s] = NegInf;
        previous[0] = emissions[0, 0];
        if (states > 1) previous[1] = emissions[0, 1];

        for (int t = 1; t < frames; t++)
        {
            for (int s = 0; s < states; s++)
            {
                double best = previous[s];
                short from = (short)s;

                if (s > 0 && previous[s - 1] > best)
                {
                    best = previous[s - 1];
                    from = (short)(s - 1);
                }

                if (s > 1 && stateToken[s] != _blankId && stateToken[s] != stateToken[s - 2]
                    && previous[s - 2] > best)
                {
                    best = previous[s - 2];
                    from = (short)(s - 2);
                }

                current[s] = best + emissions[t, s];
                back[t, s] = from;
            }

            (previous, current) = (current, previous);
        }

        int finalState = states - 1;
        if (states > 1 && previous[states - 2] > previous[states - 1])
            finalState = states - 2;

        if (previous[finalState] <= NegInf / 2)
            throw new InvalidDataException("Не удалось выровнять последовательность. Проверьте запись и порядок кан.");

        int[] path = new int[frames];
        int state = finalState;
        for (int t = frames - 1; t >= 0; t--)
        {
            path[t] = state;
            if (t > 0) state = back[t, state];
        }

        // Wav2Vec2 frame stride is 320 samples at 16 kHz = 20 ms.
        const double secondsPerFrame = 320.0 / 16000.0;
        var outputSegments = new List<AlignedKana>();

        for (int i = 0; i < targets.Count; i++)
        {
            int targetState = 2 * i + 1;
            int first = -1, last = -1;
            double confidenceSum = 0;
            int confidenceCount = 0;

            for (int t = 0; t < frames; t++)
            {
                if (path[t] == targetState)
                {
                    if (first < 0) first = t;
                    last = t;
                    confidenceSum += Math.Exp(emissions[t, targetState]);
                    confidenceCount++;
                }
            }

            if (first < 0)
            {
                outputSegments.Add(new AlignedKana(i + 1, targets[i].Kana, 0, 0, 0, "Не найдено"));
                continue;
            }

            double start = first * secondsPerFrame;
            double end = Math.Min(audio.Length / 16000.0, (last + 1) * secondsPerFrame);
            double confidence = confidenceCount == 0 ? 0 : confidenceSum / confidenceCount;
            string status = confidence >= 0.55 ? "Высокая" : confidence >= 0.25 ? "Проверить" : "Низкая";

            outputSegments.Add(new AlignedKana(i + 1, targets[i].Kana, start, end, confidence, status));
        }

        return outputSegments;
    }

    public void Dispose() => _session.Dispose();
}
