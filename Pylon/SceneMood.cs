namespace Pylon;

public sealed class SceneMood
{
    const int Rate = 50, Hist = 300, MinLag = 17, MaxLag = 50, L0 = MinLag - 1, Span = MaxLag - L0 + 2;
    readonly float[] _ring = new float[Hist], _lin = new float[Hist];
    readonly double[] _acf = new double[Span], _sm = new double[Span];
    double[] _x = [], _prev = [];
    int _head, _count;
    bool _seen, _known, _armed = true;
    double _t = -1, _agc, _fmax, _fluxAvg, _binT, _binMax, _acfT, _bpm, _onsetAt;

    public double Gain { get; private set; } = 1;
    public double Bright { get; private set; }
    public double Flux { get; private set; }
    public double Tempo { get; private set; } = 0.5;
    public double Beat { get; private set; }
    public double Energy { get; private set; }
    public double Tilt { get; private set; } = 0.5;
    public double Arousal { get; private set; }
    public double Tonal { get; private set; } = 0.5;

    static double Ease(double cur, double goal, double dt, double tau) => cur + (goal - cur) * (1 - Math.Exp(-dt / tau));
    static double F(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0;

    public void Update(double[] bands, double now)
    {
        var n = bands.Length;
        if (n < 6) return;
        if (_x.Length != n) { _x = new double[n]; _prev = new double[n]; }
        var dt = _t < 0 ? 1.0 / 60 : Math.Clamp(now - _t, 0, 0.25);
        _t = now;
        if (dt <= 0) return;

        var m = 0.0;
        for (var i = 0; i < n; i++)
        {
            var v = bands[i];
            _x[i] = v = v > 0 && v < 1e3 ? v : 0;
            if (v > m) m = v;
        }
        _agc = Math.Max(m, _agc * Math.Exp(-dt / 6));
        Gain = 1 / Math.Max(_agc, 0.2);

        double ea = 1 - Math.Exp(-dt / 0.06), sum = 0, w = 0, wi = 0, lo = 0, hi = 0, ln = 0, fl = 0;
        var third = n / 3;
        for (var i = 0; i < n; i++)
        {
            var v = Math.Min(1, _x[i] * Gain);
            var p = v * v;
            sum += v;
            w += p;
            wi += p * i;
            if (i < third) lo += p;
            else if (i >= n - third) hi += p;
            ln += Math.Log(v + 0.002);
            var d = v - _prev[i];
            if (d > 0) fl += d;
            _prev[i] += d * ea;
        }
        var level = sum / n;
        var flat = Math.Min(1, Math.Exp(ln / n) / (level + 0.002));
        _fmax = Math.Max(fl / n, _fmax * Math.Exp(-dt / 6));
        var fn = Math.Min(1, fl / n / Math.Max(_fmax, 0.02));
        Flux = Math.Max(fn, Flux * Math.Exp(-dt / 0.12));
        _fluxAvg = Ease(_fluxAvg, fn, dt, 2);

        if (w > 1e-3)
        {
            var bright = Math.Clamp((wi / w / (n - 1) - 0.15) / 0.45, 0, 1);
            var tilt = lo + hi > 1e-4 ? hi / (lo + hi) : Tilt;
            var tonal = Math.Clamp((1 - flat) * 1.2, 0, 1);
            if (!_seen) { _seen = true; (Bright, Tilt, Tonal) = (bright, tilt, tonal); }
            else
            {
                Bright = Ease(Bright, bright, dt, 1);
                Tilt = Ease(Tilt, tilt, dt, 2);
                Tonal = Ease(Tonal, tonal, dt, 2);
            }
        }
        Energy = Ease(Energy, Math.Min(1, 0.9 * level + 0.4 * fn), dt, 8);

        _binT += dt;
        _binMax = Math.Max(_binMax, fn);
        while (_binT >= 1.0 / Rate)
        {
            _binT -= 1.0 / Rate;
            _ring[_head] = (float)_binMax;
            _head = (_head + 1) % Hist;
            if (_count < Hist) _count++;
            _binMax = 0;
        }
        _acfT += dt;
        if (_acfT >= 0.5 && _count >= 200) { _acfT = 0; Estimate(); }

        Beat += dt * (_known ? _bpm : 120) / 60;
        if (fn > 0.6 && _armed && now - _onsetAt > 0.12)
        {
            _armed = false;
            _onsetAt = now;
            var e = Beat - Math.Floor(Beat);
            if (e > 0.5) e -= 1;
            if (_known && Math.Abs(e) < 0.3) Beat -= e * 0.15;
        }
        else if (fn < 0.3) _armed = true;
        Beat -= Math.Floor(Beat);
        Tempo = _known ? Math.Clamp(_bpm / 180, 0, 1) : 0.5;

        var tempoN = _known ? Math.Clamp((_bpm - 60) / 120, 0, 1) : 0.5;
        var arousal = 0.3 * tempoN + 0.25 * Math.Min(1, _fluxAvg * 2.5) + 0.3 * Energy + 0.15 * Bright;
        Arousal = Ease(Arousal, arousal, dt, 3);

        Bright = F(Bright);
        Flux = F(Flux);
        Tempo = F(Tempo);
        Beat = F(Beat);
        Energy = F(Energy);
        Tilt = F(Tilt);
        Arousal = F(Arousal);
        Tonal = F(Tonal);
    }

    void Estimate()
    {
        var n = _count;
        var start = (_head - n + Hist) % Hist;
        double mean = 0;
        for (var i = 0; i < n; i++) mean += _lin[i] = _ring[(start + i) % Hist];
        mean /= n;
        double e0 = 0;
        for (var i = 0; i < n; i++) { _lin[i] -= (float)mean; e0 += _lin[i] * _lin[i]; }
        if (e0 < 1e-3) return;
        for (var k = 0; k < Span; k++)
        {
            double acc = 0;
            for (var i = L0 + k; i < n; i++) acc += _lin[i] * _lin[i - L0 - k];
            _acf[k] = acc;
        }
        int best = -1;
        double bestScore = 0;
        for (var k = 1; k < Span - 1; k++)
        {
            _sm[k] = 0.25 * _acf[k - 1] + 0.5 * _acf[k] + 0.25 * _acf[k + 1];
            var r = Math.Log2(60.0 * Rate / (L0 + k) / 120);
            var score = _sm[k] * Math.Exp(-0.5 * r * r);
            if (score > bestScore) { bestScore = score; best = k; }
        }
        if (best < 0 || _sm[best] < 0.1 * e0) return;
        var lag = (double)(L0 + best);
        if (best > 1 && best < Span - 2)
        {
            var den = _sm[best - 1] - 2 * _sm[best] + _sm[best + 1];
            if (den < -1e-9) lag += 0.5 * (_sm[best - 1] - _sm[best + 1]) / den;
        }
        var bpm = 60.0 * Rate / lag;
        _bpm = _known ? _bpm + (bpm - _bpm) * 0.2 : bpm;
        _known = true;
    }

    public string DebugState() => $"mood bright={Bright:0.00} flux={Flux:0.00} tempo={Tempo:0.00} bpm={(_known ? _bpm : 0):0} beat={Beat:0.00} energy={Energy:0.00} tilt={Tilt:0.00} arousal={Arousal:0.00} tonal={Tonal:0.00} gain={Gain:0.00}";
}
