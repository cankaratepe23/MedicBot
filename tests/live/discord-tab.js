// Records what the signed-in Discord user hears in a voice channel.
// Load it in the Discord tab BEFORE joining the channel: it has to see the voice connection being made.
if (!live.connections) {
  live.connections = new Set();
  for (const name of ['setRemoteDescription', 'setLocalDescription', 'createOffer', 'createAnswer', 'addTransceiver']) {
    const original = RTCPeerConnection.prototype[name];
    RTCPeerConnection.prototype[name] = function (...args) {
      live.connections.add(this);
      return original.apply(this, args);
    };
  }
}

live.packets = async () => {
  let received = 0, lost = 0;
  for (const connection of live.connections) {
    if (connection.connectionState === 'closed') { live.connections.delete(connection); continue; }
    (await connection.getStats()).forEach(s => {
      if (s.type === 'inbound-rtp' && s.kind === 'audio') { received += s.packetsReceived; lost += s.packetsLost; }
    });
  }
  return { received, lost };
};

// Call this before the bot plays something. It also picks up a bot that joins later.
live.listen = async () => {
  if (live.hear) await live.hear();
  const context = live.context ??= new AudioContext({ sampleRate: live.sampleRate });
  await context.resume();
  const mix = context.createMediaStreamDestination(), sources = new Map();
  const attach = () => {
    for (const connection of live.connections)
      for (const { track } of connection.getReceivers())
        if (track?.kind === 'audio' && track.readyState === 'live' && !sources.has(track.id)) {
          const source = context.createMediaStreamSource(new MediaStream([track]));
          source.connect(mix);
          sources.set(track.id, source);
        }
  };
  attach();
  const timer = setInterval(attach, 50), chunks = [], startedAt = Date.now();
  const recorder = new MediaRecorder(mix.stream, { mimeType: 'audio/webm;codecs=opus', audioBitsPerSecond: 128000 });
  recorder.ondataavailable = e => chunks.push(e.data);
  recorder.start(250);

  // Stops and returns what was heard: when the sound began, how long it was, and its fingerprint for judge().
  live.hear = async () => {
    live.hear = null;
    await new Promise(resolve => { recorder.onstop = resolve; recorder.stop(); });
    clearInterval(timer);
    sources.forEach(source => source.disconnect());
    const audio = await context.decodeAudioData(await new Blob(chunks).arrayBuffer());
    const { start, samples } = live.trim(audio.getChannelData(0));
    return {
      beganAt: startedAt + Math.round(start / live.sampleRate * 1000), seconds: +(samples.length / live.sampleRate).toFixed(2),
      packetsSinceJoining: await live.packets(), fingerprint: JSON.stringify(live.fingerprint(samples))
    };
  };
  return { connections: [...live.connections].map(c => c.connectionState) };
};
'loaded';
