// Describes a sound as loudness in 8 frequency bands, 25 times per second, and compares two such descriptions.
// Load this file first, in both tabs.
window.live = window.live ?? {};

live.sampleRate = 48000;

// Cuts silence from both ends.
live.trim = samples => {
  const quiet = 0.004;
  let start = 0, end = samples.length;
  while (start < end && Math.abs(samples[start]) < quiet) start++;
  while (end > start && Math.abs(samples[end - 1]) < quiet) end--;
  return { start, end, samples: samples.subarray(start, end) };
};

live.fingerprint = samples => {
  const size = 2048, step = live.sampleRate / 25;
  const edges = [100, 250, 450, 750, 1200, 1900, 3000, 4800, 8000].map(hz => Math.round(hz * size / live.sampleRate));
  const window_ = Float32Array.from({ length: size }, (_, i) => 0.5 - 0.5 * Math.cos(2 * Math.PI * i / size));
  const frames = [];
  for (let at = 0; at + size <= samples.length; at += step) {
    const re = new Float32Array(size), im = new Float32Array(size);
    for (let i = 0; i < size; i++) {
      let reversed = 0;
      for (let bit = 0, x = i; bit < 11; bit++, x >>= 1) reversed = reversed << 1 | x & 1;
      re[reversed] = samples[at + i] * window_[i];
    }
    for (let span = 2; span <= size; span <<= 1) {
      const half = span >> 1, angle = -2 * Math.PI / span;
      for (let k = 0; k < half; k++) {
        const c = Math.cos(angle * k), s = Math.sin(angle * k);
        for (let i = k; i < size; i += span) {
          const j = i + half, tr = re[j] * c - im[j] * s, ti = re[j] * s + im[j] * c;
          re[j] = re[i] - tr; im[j] = im[i] - ti; re[i] += tr; im[i] += ti;
        }
      }
    }
    frames.push(edges.slice(0, 8).map((from, band) => {
      let energy = 0;
      for (let k = from; k < edges[band + 1]; k++) energy += re[k] ** 2 + im[k] ** 2;
      const db = 10 * Math.log10(energy / (edges[band + 1] - from) + 1e-9);
      return Math.max(0, Math.min(40, Math.round((db + 50) / 2)));
    }));
  }
  return frames;
};

// 0 = identical. Unrelated sounds are usually above 1.8. Tolerates lost packets and small shifts in time, and ignores volume.
// Judge by rank against other tracks, not by the number alone.
live.distance = (first, second) => {
  const relative = frames => {
    const rows = frames.map(bands => {
      const mean = bands.reduce((a, b) => a + b) / 8;
      return [...bands.map(b => b - mean), mean];
    });
    const loudness = rows.reduce((sum, row) => sum + row[8], 0) / (rows.length || 1);
    rows.forEach(row => row[8] -= loudness);
    return rows;
  };
  const a = relative(first), b = relative(second), n = a.length, m = b.length;
  if (!n || !m) return 9;
  const reach = Math.max(8, Math.abs(n - m) + 6);
  const cost = Array.from({ length: n + 1 }, () => new Float64Array(m + 1).fill(1e9));
  cost[0][0] = 0;
  for (let i = 1; i <= n; i++) {
    const middle = Math.round(i * m / n);
    for (let j = Math.max(1, middle - reach); j <= Math.min(m, middle + reach); j++) {
      let difference = 0;
      for (let k = 0; k < 9; k++) difference += Math.abs(a[i - 1][k] - b[j - 1][k]);
      difference /= 9;
      cost[i][j] = Math.min(cost[i - 1][j - 1] + difference, cost[i - 1][j] + difference + 0.5, cost[i][j - 1] + difference + 0.5);
    }
  }
  return +(cost[n][m] / Math.max(n, m)).toFixed(3);
};
'loaded';
