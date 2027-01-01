// Plays sounds through the real web UI and decides whether a recording from the Discord tab is the right sound.
// Load it in the web UI tab, signed in.
live.api = 'https://api.medicbot.comaristan.com/';

live.load = async path => {
  const response = await fetch(live.api + path, { credentials: 'include' });
  if (!response.ok) throw new Error(`${path}: ${response.status}`);
  return response;
};

live.original = async id => {
  const decoder = new OfflineAudioContext(2, live.sampleRate, live.sampleRate);
  const audio = await decoder.decodeAudioData(await (await live.load('Audio/' + id)).arrayBuffer());
  const { samples } = live.trim(audio.getChannelData(0));
  return { seconds: samples.length / live.sampleRate, fingerprint: live.fingerprint(samples) };
};

// Loads the track list, and about 50 other sounds to compare with.
live.prepare = async () => {
  live.tracks = await (await live.load('Audio?enriched=true')).json();
  const others = live.tracks.filter((_, i) => i % 30 === 4);
  live.others = [];
  for (let i = 0; i < others.length; i += 6) {
    await Promise.all(others.slice(i, i + 6).map(async track => {
      try { live.others.push({ name: track.name, ...await live.original(track.id) }); } catch { /* some files are not playable */ }
    }));
  }
  return { tracks: live.tracks.length, others: live.others.length };
};

// Clicks the button of a sound, like a user.
live.press = async name => {
  const button = [...document.querySelectorAll('button')].find(b => b.textContent.trim() === name);
  if (!button) throw new Error(`There is no button "${name}".`);
  const clickedAt = Date.now();
  button.click();
  await new Promise(resolve => setTimeout(resolve, 1500));
  return { clickedAt, notice: document.querySelector('.MuiAlert-message')?.textContent ?? null };
};

live.judge = async (name, heard) => {
  const track = live.tracks.find(t => t.name === name);
  if (!track) throw new Error(`There is no track "${name}".`);
  const original = await live.original(track.id), recording = JSON.parse(heard);
  const own = live.distance(original.fingerprint, recording);
  const others = live.others.filter(o => o.name !== name).map(o => live.distance(o.fingerprint, recording)).sort((a, b) => a - b);
  return {
    rightSound: own < others[0], own, closestOther: others[0], originalSeconds: +original.seconds.toFixed(2),
    heardSeconds: +(recording.length / 25).toFixed(2)
  };
};
'loaded';
