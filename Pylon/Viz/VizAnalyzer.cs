using System.Numerics;
using System.Windows.Media;

namespace Pylon;

public sealed class VizAnalyzer
{
    public const int N = 2048;
    const int NB = VizFrame.Bands, Hist = 13, PK = 8, MaxBin = 512, OB = 1000, OL0 = 20, OL1 = 330, VW = 160;
    const double Hz = 48000.0 / N;
    static readonly double[] Edges = [30, 60, 120, 250, 500, 1000, 2000, 5000, 12000];
    static readonly double[] Window = Make(N, i => 0.42 - 0.5 * Math.Cos(2 * Math.PI * i / N) + 0.08 * Math.Cos(4 * Math.PI * i / N));
    static readonly (double F, double[] C, double[] S)[] Syllables = [.. Enumerable.Range(2, 15).Select(k => (k * 100.0 / VW,
        Make(VW, n => Hann(n) * Math.Cos(2 * Math.PI * k * n / VW)), Make(VW, n => Hann(n) * Math.Sin(2 * Math.PI * k * n / VW))))];

    static double Hann(int n) => 0.5 - 0.5 * Math.Cos(2 * Math.PI * n / (VW - 1));
    static double[] Make(int n, Func<int, double> f) => [.. Enumerable.Range(0, n).Select(f)];

    struct Smooth
    {
        public double E, X, V;
        public Smooth(double start) => E = X = start;

        public double Step(double target, double dt, double att, double rel, double w)
        {
            E = Env(E, target, dt, att, rel);
            return Spring(ref X, ref V, E, dt, w);
        }
    }

    readonly Complex[] _fft = new Complex[N];
    readonly double[] _prevDb = Make(MaxBin + 1, _ => -110), _cur = new double[MaxBin + 1], _side = new double[MaxBin + 1];
    readonly double[][] _magHist = [.. Enumerable.Range(0, Hist).Select(_ => new double[MaxBin + 1])];
    readonly double[] _tmp = new double[32], _hE = new double[NB], _pE = new double[NB], _count = new double[NB], _chroma = new double[12];
    readonly double[] _h = new double[NB], _p = new double[NB], _pT = new double[NB];
    readonly double[] _peaks = Make(NB * 2 + 2, _ => -40);
    readonly double[] _l = new double[5], _l1 = new double[5], _l2 = new double[5], _bandPeak = new double[5], _pre = new double[3];
    readonly double[] _flux = new double[45];
    readonly float[] _onsets = new float[OB], _x = new float[OB], _z = new float[OB], _acf = new float[OL1 + 2];
    readonly double[] _voxBuf = new double[VW], _varT = new double[4], _varX = new double[4], _varV = new double[4];
    readonly double[] _palTarget = new double[24], _palX = new double[24], _palV = new double[24];
    readonly Smooth[] _sH = new Smooth[NB], _sP = new Smooth[NB];
    Smooth _sLevel, _sCen = new(0.5), _sCalm = new(1), _sChx, _sChy, _sKick, _sSnare, _sClap, _sAtk, _sVoice, _sPulse, _sSpeed = new(0.2);

    double _now, _acc;
    int _histPos, _fluxN, _fluxPos, _dq, _onsetPos, _onsetFill, _voxPos, _candN;
    bool _first = true, _palSet;
    double _kickPeak, _dqPerc, _dqM2, _dqM3;
    double _kickT, _snareT, _clapT, _atkT, _lastKick = -9, _lastSnare = -9, _lastClap = -9, _lastAtk = -9;
    double _onsetT = -1, _bpmT, _bpmCur, _bpmConf, _bpmConfRaw, _cand, _silent;
    double _period = 0.5, _periodS = 0.5, _phase, _pend;
    double _voxT = -1, _centreSlow = -1, _centreFast, _gate;
    double _shortL, _longL, _shortC = 0.5, _longC = 0.5, _lastSection;

    bool _kickOn, _snareOn, _clapOn, _atkOn;
    double _rawLevel, _onEnv, _rawCen, _chx, _chy, _voxH, _voxT2, _voxBins, _centre;

    double _low, _mid, _high, _level, _cen = 0.5, _calm = 1, _chHue, _chStr, _atk, _speed = 0.2, _flow;
    readonly double[] _H = new double[NB], _P = new double[NB], _BF = new double[NB], _var = new double[4];

    public double Kick { get; private set; }
    public double Snare { get; private set; }
    public double Clap { get; private set; }
    public double Voice { get; private set; }
    public double Pulse { get; private set; }
    public int Bpm { get; private set; }
    public int Kicks { get; private set; }
    public int Snares { get; private set; }
    public int Claps { get; private set; }

    public string DebugState() => $"viz bpm={Bpm} conf={_bpmConf:0.00} voice={Voice:0.00} kick={Kick:0.00} kicks={Kicks} snares={Snares} claps={Claps}";

    static double Clamp01(double v) => Math.Min(1, Math.Max(0, v));
    static double SStep(double a, double b, double x) { var t = Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }
    static double Env(double cur, double tgt, double dt, double att, double rel) => cur + (tgt - cur) * (1 - Math.Exp(-dt / (tgt > cur ? att : rel)));

    static double Spring(ref double x, ref double v, double target, double dt, double w)
    {
        double y = x - target, e = Math.Exp(-w * dt), next = (y + (v + w * y) * dt) * e;
        v = (v - w * (v + w * y) * dt) * e;
        return x = next + target;
    }

    static double Median(double[] a, int n)
    {
        for (var i = 1; i < n; i++)
        {
            var v = a[i];
            var j = i - 1;
            while (j >= 0 && a[j] > v) { a[j + 1] = a[j]; j--; }
            a[j + 1] = v;
        }
        return a[n >> 1];
    }

    double NormBand(int key, double db, double dt, double window)
    {
        var peak = Math.Max(db, _peaks[key] - 6 * dt);
        _peaks[key] = Math.Max(peak, -60);
        return Math.Pow(Clamp01((db - (_peaks[key] - window)) / window), 1.5) * SStep(-90, -70, db);
    }

    public void SetPalette(Color[] colors)
    {
        for (var i = 0; i < 24; i++)
        {
            var c = colors[i / 3];
            _palTarget[i] = Math.Pow((i % 3 == 0 ? c.R : i % 3 == 1 ? c.G : c.B) / 255.0, 2.2);
        }
        if (_palSet) return;
        _palSet = true;
        Array.Copy(_palTarget, _palX, 24);
    }

    public void Update(float[] mid, float[] side, double dt, double gain, (bool Word, bool On)? lyric = null)
    {
        _acc += dt;
        if (_acc < 0.0155) return;
        dt = Math.Min(0.1, _acc);
        _acc = 0;
        _now += dt;
        Spectrum(mid, side, dt);
        Analyze(dt, gain, lyric);
        for (var i = 0; i < 24; i++) Spring(ref _palX[i], ref _palV[i], _palTarget[i], dt, 2.5);
    }

    void Transform(float[] samples)
    {
        for (var i = 0; i < N; i++) _fft[i] = float.IsFinite(samples[i]) ? samples[i] * Window[i] : 0;
        AudioTap.Fft(_fft);
    }

    void Spectrum(float[] mid, float[] side, double dt)
    {
        Transform(side);
        for (var i = 1; i <= MaxBin; i++) _side[i] = Math.Max(1e-11, (_fft[i].Real * _fft[i].Real + _fft[i].Imaginary * _fft[i].Imaginary) / ((double)N * N));
        Transform(mid);
        var cur = _magHist[_histPos];
        _histPos = (_histPos + 1) % Hist;
        double flux = 0, power = 0, moment = 0, kickD = 0, snareD = 0, highD = 0;
        int kickN = 0, snareN = 0, highN = 0;
        for (var i = 1; i <= MaxBin; i++)
        {
            var db = 20 * Math.Log10(_fft[i].Magnitude / N);
            if (!(db > -110)) db = -110;
            cur[i] = _cur[i] = Math.Pow(10, db / 20);
            double f = i * Hz, d = Math.Max(0, db - _prevDb[i]);
            flux += d;
            _prevDb[i] = db;
            if (f >= 40 && f <= 120) { kickD += d; kickN++; }
            else if (f >= 150 && f <= 250) { snareD += d; snareN++; }
            if (f >= 2000 && f <= 5000) { highD += d; highN++; }
            var pw = cur[i] * cur[i];
            if (f > 60) { power += pw; moment += pw * f; }
        }

        Array.Clear(_hE);
        Array.Clear(_pE);
        Array.Clear(_count);
        Array.Clear(_chroma);
        var b = 0;
        double voxH = 0, voxT = 0, voxN = 0, centred = 0, all = 0;
        for (var i = 1; i <= MaxBin; i++)
        {
            var f = i * Hz;
            if (f < Edges[0]) continue;
            while (b < NB - 1 && f >= Edges[b + 1]) b++;
            for (var k = 0; k < Hist; k++) _tmp[k] = _magHist[k][i];
            var hm = Median(_tmp, Hist);
            int lo = Math.Max(1, i - PK), hi = Math.Min(MaxBin, i + PK), n = 0;
            for (var j = lo; j <= hi; j++) _tmp[n++] = _cur[j];
            var pm = Median(_tmp, n);
            double h2 = hm * hm, p2 = pm * pm, mh = h2 / (h2 + p2 + 1e-24), m2 = _cur[i] * _cur[i];
            _hE[b] += m2 * mh;
            _pE[b] += m2 * (1 - mh);
            _count[b]++;
            if (f >= 300 && f <= 3400)
            {
                var w = SStep(0.2, 0.05, _side[i] / (m2 + 1e-20));
                voxH += m2 * mh * w;
                voxT += m2 * w;
                voxN++;
                centred += m2 * w;
                all += m2;
            }
            if (f > 80 && f < 2000) _chroma[(((int)Math.Round(12 * Math.Log2(f / 440)) + 69) % 12 + 12) % 12] += m2 * mh;
        }
        (_voxH, _voxT2, _voxBins, _centre) = (voxH, voxT, voxN, all > 0 ? centred / all : 0);

        for (var k = 0; k < NB; k++)
        {
            var c = Math.Max(_count[k], 1);
            _h[k] = NormBand(k, 10 * Math.Log10(_hE[k] / c + 1e-12), dt, 30);
            _p[k] = NormBand(NB + k, 10 * Math.Log10(_pE[k] / c + 1e-12), dt, 24);
        }
        double cx = 0, cy = 0, total = 0;
        for (var k = 0; k < 12; k++)
        {
            cx += _chroma[k] * Math.Cos(2 * Math.PI * k / 12);
            cy += _chroma[k] * Math.Sin(2 * Math.PI * k / 12);
            total += _chroma[k];
        }
        (_chx, _chy) = total > 1e-12 ? (cx / total, cy / total) : (0, 0);
        var centroid = power > 0 ? moment / power : 1000;
        _rawCen = Clamp01((Math.Log2(centroid) - Math.Log2(250)) / (Math.Log2(6000) - Math.Log2(250)));
        _rawLevel = NormBand(NB * 2, 10 * Math.Log10(power / MaxBin + 1e-12), dt, 30);

        Drums(dt);

        var mean = flux / MaxBin;
        _flux[_fluxPos] = mean;
        _fluxPos = (_fluxPos + 1) % _flux.Length;
        _fluxN = Math.Min(_flux.Length, _fluxN + 1);
        double m = 0, s = 0;
        for (var i = 0; i < _fluxN; i++) m += _flux[i];
        m /= _fluxN;
        for (var i = 0; i < _fluxN; i++) s += (_flux[i] - m) * (_flux[i] - m);
        _atkOn = mean > m + 1.5 * Math.Sqrt(s / _fluxN) && mean > 0.6 && _now - _lastAtk > 0.1;
        _onEnv = kickD / kickN + 0.5 * (0.5 * (snareD / snareN) + highD / highN) + 0.3 * mean;
    }

    double BandDb(double lo, double hi)
    {
        double e = 0;
        for (int i = (int)Math.Ceiling(lo / Hz), end = Math.Min(MaxBin, (int)Math.Floor(hi / Hz)); i <= end; i++) e += _cur[i] * _cur[i];
        return 10 * Math.Log10(e + 1e-12);
    }

    void Drums(double dt)
    {
        (_l[0], _l[1], _l[2], _l[3], _l[4]) = (BandDb(40, 120), BandDb(150, 250), BandDb(2000, 5000), BandDb(1000, 4000), BandDb(6000, 12000));
        if (_first)
        {
            _first = false;
            Array.Copy(_l, _l1, 5);
            Array.Copy(_l, _l2, 5);
            Array.Copy(_l, _bandPeak, 5);
        }
        double Rise(int i) => Math.Max(0, _l[i] - Math.Min(_l1[i], _l2[i]));
        double kickRise = Rise(0), highRise = Rise(2), clapRise = Rise(3);
        _kickPeak = Math.Max(kickRise, _kickPeak * Math.Exp(-dt / 3));
        for (var i = 0; i < 5; i++) _bandPeak[i] = Math.Max(_l[i], _bandPeak[i] - 4 * dt);
        _kickOn = kickRise > Math.Max(6, 0.62 * _kickPeak) && _l[0] > _l[1] - 3 && _now - _lastKick > 0.2;
        _snareOn = _clapOn = false;
        if (_dq > 0)
        {
            if (--_dq == 0)
            {
                double gl = _l[1] - _pre[0], gs = _l[2] - _pre[1], gc = _l[3] - _pre[2];
                var body = gl > 6 && _l[1] - _l[3] > -6;
                var perc = _dqPerc > 0.5;
                if (perc && body && _dqM2 > _bandPeak[2] - 10 && gs > 8 && _now - _lastSnare > 0.12) _snareOn = true;
                else if (perc && !body && _dqM3 > _bandPeak[3] - 10 && gc > 8 && _now - _lastClap > 0.12) _clapOn = true;
            }
        }
        else if (highRise > 8 || clapRise > 8)
        {
            _dq = 3;
            for (var i = 0; i < 3; i++) _pre[i] = Math.Min(_l1[i + 1], _l2[i + 1]);
            (_dqPerc, _dqM2, _dqM3) = (0, -200, -200);
        }
        if (_dq > 0)
        {
            _dqPerc = Math.Max(_dqPerc, (_pE[5] + _pE[6]) / (_hE[5] + _hE[6] + _pE[5] + _pE[6] + 1e-20));
            _dqM2 = Math.Max(_dqM2, _l[2]);
            _dqM3 = Math.Max(_dqM3, _l[3]);
        }
        Array.Copy(_l2, _l1, 5);
        Array.Copy(_l, _l2, 5);
    }

    void Analyze(double dt, double gain, (bool Word, bool On)? lyric)
    {
        for (var i = 0; i < NB; i++)
        {
            _pT[i] = Math.Max(_pT[i] * Math.Exp(-dt / 0.2), _p[i]);
            _H[i] = _sH[i].Step(_h[i], dt, 0.07, 0.4, 12);
            _P[i] = _sP[i].Step(_pT[i], dt, 0.04, 0.3, 16);
            _BF[i] += dt * (0.15 + 1.5 * gain * (_H[i] + 0.7 * _P[i])) * (1 - 0.5 * _calm);
        }
        _low = Clamp01((_H[0] + _H[1] + _P[0] + _P[1]) * 0.5);
        _mid = Clamp01((_H[3] + _H[4] + _H[5]) / 3 + (_P[3] + _P[4] + _P[5]) / 6);
        _high = Clamp01((_H[6] + _H[7] + _P[6] + _P[7]) * 0.5);
        _level = _sLevel.Step(_rawLevel, dt, 0.08, 0.5, 10);
        _cen = _sCen.Step(_rawLevel > 0.05 ? _rawCen : _sCen.E, dt, 0.3, 0.8, 5);
        _calm = _sCalm.Step(_level < 0.04 ? 1 : 0, dt, 1.5, 0.8, 3);
        double chx = _sChx.Step(_chx, dt, 0.3, 0.6, 6), chy = _sChy.Step(_chy, dt, 0.3, 0.6, 6);
        _chHue = Math.Atan2(chy, chx) / (2 * Math.PI);
        _chStr = Clamp01(Math.Sqrt(chx * chx + chy * chy) * 1.5);

        if (_kickOn)
        {
            (_lastKick, _kickT) = (_now, 1);
            Kicks++;
            var e = _phase - Math.Round(_phase);
            if (Math.Abs(e) < 0.2) _pend = Math.Clamp(_pend - 0.35 * e, -0.25, 0.25);
        }
        if (_snareOn) { (_lastSnare, _snareT) = (_now, 1); Snares++; }
        if (_clapOn) { (_lastClap, _clapT) = (_now, 1); Claps++; }
        if (_atkOn) (_lastAtk, _atkT) = (_now, 1);
        _kickT *= Math.Exp(-dt / 0.22);
        _snareT *= Math.Exp(-dt / 0.16);
        _clapT *= Math.Exp(-dt / 0.12);
        _atkT *= Math.Exp(-dt / 0.14);
        Kick = _sKick.Step(_kickT, dt, 0.06, 0.35, 14);
        Snare = _sSnare.Step(_snareT, dt, 0.04, 0.25, 16);
        Clap = _sClap.Step(_clapT, dt, 0.03, 0.2, 18);
        _atk = _sAtk.Step(_atkT, dt, 0.04, 0.3, 16);
        VoiceStep(dt, lyric);

        PushOnset(_onEnv);
        _silent = _calm > 0.8 ? _silent + dt : 0;
        if (_silent > 3 && _bpmCur != 0) (_bpmCur, _onsetFill, _bpmConfRaw) = (0, 0, 0);
        _bpmT += dt;
        if (_bpmT >= 0.25) { _bpmT = 0; EstimateBpm(); }
        _bpmConf = Env(_bpmConf, _bpmConfRaw, dt, 0.8, 1.5);
        if (_bpmCur != 0) _period = 60 / _bpmCur;
        _periodS = Env(_periodS, _period, dt, 2, 2);
        var corr = _pend * (1 - Math.Exp(-dt / 0.5));
        _pend -= corr;
        _phase += dt / _periodS + corr;
        var cw = 0.5 + 0.5 * Math.Cos(2 * Math.PI * _phase);
        Pulse = _sPulse.Step(cw * cw * cw * SStep(0.25, 0.6, _bpmConf), dt, 0.03, 0.03, 18);
        Bpm = _bpmCur != 0 && _bpmConf > 0.35 ? (int)Math.Round(_bpmCur) : 0;
        var tf = 1 + (Math.Clamp(60 / _periodS / 120, 0.6, 1.6) - 1) * SStep(0.25, 0.6, _bpmConf);
        _speed = _sSpeed.Step((0.25 + 0.9 * _level + 0.35 * Kick + 0.2 * _high + 0.15 * Voice) * tf * (1 - 0.45 * _calm) * (0.7 + 0.3 * gain), dt, 0.3, 0.8, 4);
        _flow += dt * _speed;

        _shortL = Env(_shortL, _rawLevel, dt, 0.8, 0.8);
        _longL = Env(_longL, _rawLevel, dt, 6, 6);
        _shortC = Env(_shortC, _rawCen, dt, 0.8, 0.8);
        _longC = Env(_longC, _rawCen, dt, 6, 6);
        var novelty = Math.Abs(_shortL - _longL) * 2 + Math.Abs(_shortC - _longC) * 1.5;
        if ((novelty > 0.3 && _now - _lastSection > 6) || _now - _lastSection > 30)
        {
            _lastSection = _now;
            for (var i = 0; i < 4; i++) _varT[i] = Random.Shared.NextDouble() * 2 - 1;
        }
        for (var i = 0; i < 4; i++)
            _var[i] = Spring(ref _varX[i], ref _varV[i], _varT[i], dt, 0.9) + 0.45 * Math.Sin(_now * 0.037 * (i + 1) + i * 1.7) + 0.3 * Math.Sin(_now * 0.013 * (i + 2) + i * 4.1);
    }

    void VoiceStep(double dt, (bool Word, bool On)? lyric)
    {
        var tonal = _voxT2 > 1e-14 ? _voxH / _voxT2 : 0;
        if (_centreSlow < 0) _centreSlow = _centreFast = _centre;
        _centreSlow = Env(_centreSlow, _centre, dt, 0.15, 0.3);
        _centreFast = Env(_centreFast, _centre, dt, 0.01, 0.05);
        var x = 10 * Math.Log10(_voxH / Math.Max(_voxBins, 1) + 1e-14);
        if (_voxT < 0) _voxT = _now;
        var n = Math.Min(VW, (int)Math.Floor((_now - _voxT) * 100));
        for (var i = 0; i < n; i++) { _voxBuf[_voxPos] = Math.Max(x, -100); _voxPos = (_voxPos + 1) % VW; }
        _voxT += n / 100.0;
        double mean = 0, syllabic = 0, total = 0;
        for (var i = 0; i < VW; i++) mean += _voxBuf[i];
        mean /= VW;
        foreach (var (f, c, s) in Syllables)
        {
            double re = 0, im = 0;
            for (var i = 0; i < VW; i++)
            {
                var v = _voxBuf[(_voxPos + i) % VW] - mean;
                re += v * c[i];
                im += v * s[i];
            }
            var e = re * re + im * im;
            total += e;
            if (f >= 3 && f <= 8.2) syllabic += e;
        }
        double depth = Math.Sqrt(syllabic) / 40, ratio = syllabic / (total + 1e-9);
        _gate = Env(_gate, SStep(0.35, 0.65, tonal) * SStep(1.2, 3.5, depth) * SStep(0.35, 0.6, ratio) * SStep(0.55, 0.8, _centreSlow), dt, 0.15, 0.35);
        var loud = NormBand(NB * 2 + 1, x, dt, 24);
        var target = Clamp01(_gate * 1.6) * loud * SStep(0.55, 0.8, _centreFast);
        if (lyric is { } l) target = !l.On ? 0 : l.Word ? 1 : Math.Max(target, 0.5 * loud);
        Voice = _sVoice.Step(target, dt, 0.006, 0.11, 90);
    }

    void PushOnset(double v)
    {
        if (_onsetT < 0) _onsetT = _now;
        var n = Math.Min(50, (int)Math.Floor((_now - _onsetT) * 100));
        for (var i = 0; i < n; i++) { _onsets[_onsetPos] = (float)(v / n); _onsetPos = (_onsetPos + 1) % OB; }
        _onsetT += n / 100.0;
        _onsetFill = Math.Min(OB, _onsetFill + n);
    }

    bool TempoAcf(out double mean)
    {
        var n = _onsetFill;
        mean = 0;
        for (var i = 0; i < n; i++) _x[i] = _onsets[(_onsetPos - n + i + OB) % OB];
        double run = 0, a0 = 0;
        for (var i = 0; i < n; i++)
        {
            var y = 0.25 * _x[Math.Max(0, i - 1)] + 0.5 * _x[i] + 0.25 * _x[Math.Min(n - 1, i + 1)];
            run += _x[i];
            if (i >= 50) run -= _x[i - 50];
            _z[i] = (float)Math.Max(0, y - run / Math.Min(i + 1, 50));
            a0 += (double)_z[i] * _z[i];
        }
        a0 /= n;
        if (a0 < 1e-6) return false;
        for (var lag = OL0; lag <= OL1 + 1; lag++)
        {
            double s = 0;
            for (var i = 0; i + lag < n; i++) s += (double)_z[i] * _z[i + lag];
            _acf[lag] = (float)(s / (n - lag) / a0);
        }
        for (var lag = OL0; lag <= OL1; lag++) mean += _acf[lag];
        mean /= OL1 - OL0 + 1;
        return true;
    }

    double At(double lag)
    {
        var i = (int)Math.Floor(lag);
        var f = lag - i;
        return _acf[i] * (1 - f) + _acf[i + 1] * f;
    }

    double Score(double bpm, double mean)
    {
        double t = 6000 / bpm, s = 0, w = 0;
        for (var k = 1; k <= 4; k++)
        {
            if (k * t > OL1) break;
            var wk = k == 1 ? 1 : k == 2 ? 0.5 : k == 3 ? 0.33 : 0.25;
            s += wk * At(k * t);
            w += wk;
        }
        var o = bpm < 80 ? Math.Log2(bpm / 80) : bpm > 175 ? Math.Log2(bpm / 175) : 0;
        return (s / w - mean) * Math.Exp(-0.5 * (o / 0.25) * (o / 0.25));
    }

    double Confidence(double bpm, double mean) => Clamp01((At(6000 / bpm) - mean) / 0.3) * Clamp01((_onsetFill - 300) / 500.0);

    void EstimateBpm()
    {
        if (_onsetFill < 400) return;
        if (!TempoAcf(out var mean)) { _bpmConfRaw = 0; return; }
        double best = 60, bs = -1e9;
        for (var b = 60.0; b <= 200; b += 0.5)
        {
            var sc = Score(b, mean);
            if (sc > bs) (bs, best) = (sc, b);
        }
        double doubled = best * 2, halved = best / 2;
        for (var k = 0; k < 2; k++)
        {
            var alt = k == 0 ? doubled : halved;
            if (alt < 78 || alt > 178) continue;
            var sa = Score(alt, mean);
            if (alt > best ? At(6000 / alt) > 0.9 * At(6000 / best) && sa > 0.75 * bs : sa > 1.1 * bs) (best, bs) = (alt, sa);
        }
        double l = Score(best - 0.5, mean), r = Score(best + 0.5, mean), den = l - 2 * bs + r;
        if (den < 0) best += 0.5 * (l - r) / (2 * den);
        if (_bpmCur == 0) { if (Confidence(best, mean) > 0.35) (_bpmCur, _candN) = (best, 0); }
        else if (Math.Abs(best / _bpmCur - 1) < 0.04) { _bpmCur += (best - _bpmCur) * 0.25; _candN = 0; }
        else if (bs > 1.15 * Score(_bpmCur, mean))
        {
            _candN = Math.Abs(best / (_cand == 0 ? 1 : _cand) - 1) < 0.04 ? _candN + 1 : 1;
            _cand = best;
            if (_candN >= 6) (_bpmCur, _candN) = (best, 0);
        }
        else _candN = 0;
        _bpmConfRaw = _bpmCur != 0 ? Confidence(_bpmCur, mean) : 0;
    }

    Vector3 Pal(int i) => new((float)_palX[i * 3], (float)_palX[i * 3 + 1], (float)_palX[i * 3 + 2]);

    public void Fill(VizFrame f)
    {
        (f.Flow, f.Bass, f.Mid, f.High, f.Level) = (_flow, _low, _mid, _high, _level);
        (f.Kick, f.Pulse, f.Centroid, f.Calm) = (Kick, Pulse, _cen, _calm);
        (f.Attack, f.Speed, f.ChromaHue, f.ChromaStrength) = (_atk, _speed, _chHue, _chStr);
        (f.Snare, f.Clap, f.Voice) = (Snare, Clap, Voice);
        Array.Copy(_H, f.H, NB);
        Array.Copy(_P, f.P, NB);
        Array.Copy(_BF, f.BF, NB);
        Array.Copy(_var, f.Var, 4);
        var sat = (float)(0.8 + 0.35 * _level - 0.15 * _calm);
        Vector3 Saturate(Vector3 v)
        {
            var lum = new Vector3(v.X * 0.2126f + v.Y * 0.7152f + v.Z * 0.0722f);
            return Vector3.Max(Vector3.Zero, lum + (v - lum) * sat);
        }
        Vector3 p0 = Pal(0), p1 = Pal(1), p2 = Pal(2);
        f.Base[0] = Saturate(Vector3.Lerp(p0, p1, (float)(0.28 * _cen)));
        f.Base[1] = Saturate(Vector3.Lerp(p1, p2, (float)(0.22 * _level + 0.08 * (_var[1] * 0.5 + 0.5))));
        f.Base[2] = Saturate(Vector3.Lerp(p2, p0, (float)(0.15 * (1 - _cen))));
        for (var i = 0; i < 5; i++) f.Ring[i] = Saturate(Pal(3 + i));
    }
}
