// The audio probe's analysis (tools/audio-probe/README.md): analyze <rec.wav> <phases.log> lists every gap of the recorded
// constant tone on the phase log's clock: a stretch of silence (1 ms windows under a fifth of the amplitude) or a click (a
// sample where the tone is not a sine: x[n+1] != 2cos(w) x[n] - x[n-1], beyond 20 times the idle baseline), events within
// 20 ms merged. The recording is aligned on the first cut and checked on the last. The fades: for each "fade-…" phase, the
// largest change of the tone's envelope (its peak in 10 ms windows) within 20 ms, in the music's volume steps (255 = the
// tone's full amplitude), beside the fade's usual change; a stall's step shows as the largest.
using System.Globalization;
var wav = File.ReadAllBytes(args[0]);
// the format (16-bit PCM, any rate, mono or stereo: channels are averaged) and the samples
int channels = 1, rate = 44100;
int data = 12;
while (!(wav[data] == 'd' && wav[data + 1] == 'a' && wav[data + 2] == 't' && wav[data + 3] == 'a'))
{
    if (wav[data] == 'f' && wav[data + 1] == 'm' && wav[data + 2] == 't') { channels = BitConverter.ToInt16(wav, data + 10); rate = BitConverter.ToInt32(wav, data + 12); }
    data += 8 + BitConverter.ToInt32(wav, data + 4);
}
int n = BitConverter.ToInt32(wav, data + 4) / 2 / channels; if (n <= 0 || data + 8 + 2 * channels * n > wav.Length) n = (wav.Length - data - 8) / 2 / channels;
var x = new double[n];
for (int i = 0; i < n; i++)
{
    double sum = 0;
    for (int ch = 0; ch < channels; ch++) sum += BitConverter.ToInt16(wav, data + 8 + 2 * (channels * i + ch)) / 32768.0;
    x[i] = sum / channels;
}
const double f = 440;
var phases = File.ReadAllLines(args[1]).Select(l => l.Split('\t')).Where(p => p.Length >= 2).Select(p => (T: double.Parse(p[0], CultureInfo.InvariantCulture), What: string.Join(" ", p.Skip(1)))).ToList();
// the amplitude: the median of 10 ms peaks; the onset: the first sample above half of it
int ten = rate / 100;
var peaks = new List<double>(); for (int i = 0; i + ten < n; i += ten) peaks.Add(Enumerable.Range(i, ten).Max(k => Math.Abs(x[k])));
double A = peaks.Where(p => p > 0.01).Order().ElementAt(peaks.Count(p => p > 0.01) / 2);
int onset = Array.FindIndex(x, v => Math.Abs(v) > A / 2);
// the recording's sample → the log's clock: anchored on the first cut (the first stretch of silence after the onset is the
// first "cut stop" of the log); the last cut checks the alignment
int anchor = onset; while (Math.Abs(x[anchor]) > A / 5 || Enumerable.Range(anchor, ten).Any(k => Math.Abs(x[k]) > A / 5)) anchor++;
double cutAt = phases.First(p => p.What.StartsWith("cut stop")).T;
double ToLog(int i) => cutAt + (i - anchor) * 1000 / rate;
int last = Array.FindLastIndex(x, v => Math.Abs(v) > A / 2);
Console.WriteLine($"anchor: silence at sample {anchor} = first cut, logged {cutAt:0.0} ms");
Console.WriteLine($"recording {n / rate:0.00} s, tone amplitude {A:0.000}, onset at sample {onset}, tone end {ToLog(last):0} ms");
// silence: 1 ms windows whose peak is under a fifth of the amplitude
var events = new List<(int From, int To, string Kind)>();
int w = rate / 1000;
for (int i = onset; i + w < last; i += w)
{
    double peak = 0; for (int k = i; k < i + w; k++) peak = Math.Max(peak, Math.Abs(x[k]));
    if (peak < A / 5) events.Add((i, i + w, "silence"));
}
// discontinuities: a pure sine satisfies x[n+1] = 2cos(w) x[n] − x[n−1]; the residual against the baseline of the first idle second
double c = 2 * Math.Cos(2 * Math.PI * f / rate);
var r = new double[n]; for (int i = onset + 1; i < last - 1; i++) r[i] = Math.Abs(x[i + 1] - c * x[i] + x[i - 1]);
var baseline = r.Skip(onset + rate / 10).Take(rate).Order().ToArray();
double thr = Math.Max(20 * baseline[(int)(baseline.Length * 0.999)], 0.05 * A);
for (int i = onset + 1; i < last - 1; i++) if (r[i] > thr) events.Add((i, i + 1, "click"));
// merge within 20 ms
events.Sort((a, b) => a.From.CompareTo(b.From));
var gaps = new List<(int From, int To, bool Silent)>();
foreach (var e in events)
    if (gaps.Count > 0 && e.From - gaps[^1].To < rate / 50) gaps[^1] = (gaps[^1].From, Math.Max(gaps[^1].To, e.To), gaps[^1].Silent || e.Kind == "silence");
    else gaps.Add((e.From, e.To, e.Kind == "silence"));
Console.WriteLine($"discontinuity threshold {thr:0.0000} (idle baseline p99.9 {baseline[(int)(baseline.Length * 0.999)]:0.00000})");
Console.WriteLine($"gaps: {gaps.Count}");
foreach (var g in gaps)
{
    double t = ToLog(g.From), len = (g.To - g.From) * 1000 / rate;
    var during = phases.Where(p => p.T <= t).LastOrDefault();
    Console.WriteLine($"  {t,8:0} ms  {(g.Silent ? $"silence {len:0} ms" : "click (discontinuity, no silence)"),-34} last logged: {during.T:0} {during.What}");
}
var lastCut = phases.Last(p => p.What.StartsWith("cut stop")).T;
var cutGaps = gaps.Where(g => g.Silent && Math.Abs(ToLog(g.From) - lastCut) < 500).ToList();
Console.WriteLine(cutGaps.Count == 1 ? $"check: the last cut, logged {lastCut:0.0} ms, recorded at {ToLog(cutGaps[0].From):0.0} ms" : "check: FAILED, the last cut is not where the log has it");
// the fades: the envelope in 10 ms windows on the log's clock, its largest change within 20 ms in volume steps of 255
int FromLog(double t) => anchor + (int)((t - cutAt) * rate / 1000);
foreach (var start in phases.Where(p => p.What.StartsWith("fade-") && p.What.Contains("start")))
{
    string rule = start.What.Split(' ')[0];
    double end = phases.FirstOrDefault(p => p.What.StartsWith(rule + " end")).T;
    if (end <= start.T) continue;
    var env = new List<(double T, double Steps)>();
    for (int i = FromLog(start.T); i + ten < Math.Min(n, FromLog(end)); i += ten)
    {
        double peak = 0; for (int k = i; k < i + ten; k++) peak = Math.Max(peak, Math.Abs(x[k]));
        env.Add((ToLog(i), peak / A * 255));
    }
    var changes = Enumerable.Range(0, Math.Max(0, env.Count - 2)).Select(i => (env[i].T, Change: Math.Abs(env[i + 2].Steps - env[i].Steps))).ToList();
    if (changes.Count == 0) continue;
    var largest = changes.MaxBy(c => c.Change);
    var moving = changes.Where(c => c.Change > 0.5).Select(c => c.Change).Order().ToList();
    double usual = moving.Count > 0 ? moving[moving.Count / 2] : 0;
    var block = phases.Where(p => p.T >= start.T && p.T <= end && p.What.StartsWith("block start")).Select(p => p.T).FirstOrDefault();
    // around the stall: from its start to half a second after it (the next block of the driver included)
    var around = changes.Where(c => c.T >= block && c.T <= block + 800).DefaultIfEmpty().MaxBy(c => c.Change);
    Console.WriteLine($"{rule}: largest change within 20 ms {largest.Change:0.0} of 255 at {largest.T:0} ms ({largest.T - block:+0;-0} ms from the stall's start); "
        + $"around the stall {around.Change:0.0}; usual change while it fades {usual:0.0}; level {env[0].Steps:0} to {env.Min(e => e.Steps):0}");
}
Console.WriteLine("phases:");
foreach (var p in phases) Console.WriteLine($"  {p.T,8:0.0}  {p.What}");
