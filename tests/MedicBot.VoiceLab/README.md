# Voice lab

Tests and measures the voice commands without the bot. Run it without arguments to see all commands.

    dotnet build -c Release tests/MedicBot.VoiceLab
    tests/MedicBot.VoiceLab/bin/Release/net10.0/MedicBot.VoiceLab check

- After a change of the matching, the wake phrase or the timing: `check` (one second), then `score`.
- After a change of the listener: `split` and `chain`. `chain` plays recordings in real time as eight people, through
  everything between Discord and the decision to play. Two runs can differ by about 5 points, so look at the missed
  commands before you believe a small difference.
- After a change of the Discord connection: `live` or `listener`. They join a real test channel with the login that is saved
  in the user secrets, and refuse every other channel.

`jobs.json` describes the recordings: `id` (the name of the wav file), `text`, `kind` ("hey medic", "medic", "medicbot" or
"talk"), `track` (the name that should play) and `voice`. Recordings are 16 kHz, mono, 16 bit.

The results so far come from computer voices. Recordings of real people are still missing. Never add them to the repository.
