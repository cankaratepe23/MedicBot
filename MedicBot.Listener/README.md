# MedicBot.Listener

The listening half of the voice commands: "hey medic" and the name of a track. It joins a voice channel with its own bot
account, turns the speech of people who agreed to it into text, and gives the text to MedicBot. MedicBot decides what to play.

It is a separate program for three reasons: an account can have only one voice connection in a server, a crash in the
speech library must not stop the bot, and the bot's solution is built on the server at every restart.

Sound and text are never stored, and recognized text is never written to a log.

## Install

1. Make a folder with the models:

   | File | From |
   | --- | --- |
   | `encoder.int8.onnx`, `decoder.int8.onnx`, `joiner.int8.onnx`, `tokens.txt` | [oayk/zipformer-asr-turkish-v2](https://huggingface.co/oayk/zipformer-asr-turkish-v2), the int8 version with full context (Apache 2.0) |
   | `silero_vad.onnx` | [snakers4/silero-vad](https://github.com/snakers4/silero-vad), version 6.3 (MIT) |
   | `libdave.so` (Linux) or `libdave.dll` (Windows) | [discord/libdave](https://github.com/discord/libdave/releases), version 1.3.0 with boringssl (MIT) |

2. Build it on your own computer and copy it to the server, outside the folder of the bot:

   ```
   dotnet publish MedicBot.Listener -c Release -r linux-x64 --self-contained false -o listener
   ```

3. Add these settings to the service of the bot, then restart it:

   ```
   MedicBot_Listening__Program=/usr/bin/nice
   MedicBot_Listening__Arguments=-n 10 /home/ubuntu/.dotnet/dotnet /home/ubuntu/medicbot-listener/MedicBot.Listener.dll
   MedicBot_Listening__ModelFolder=/home/ubuntu/medicbot-listener-models
   MedicBot_Listening__Token=<token of the second bot account>
   ```

   `nice` makes the bot and Lavalink more important than the listener. Start it through `dotnet`: a program that was copied
   from Windows is not allowed to run on Linux, and it would not find .NET.

4. Invite the second bot account to the server. It needs the permissions to see and to join voice channels.

Without `Program` and `Token`, voice commands do not exist. With them, they are still off until somebody who manages the
server uses `*listen on`, and the bot listens only to people who used `*listen me`.

## Good to know

- It is in a channel only while MedicBot is there together with a person who agreed. After 10 minutes without use it stops.
- It needs about 300 MB of memory. Eight people who speak at the same time use about 65% of one core on the server.
- After a change of `ListenerMessages.cs` both programs must be updated.
- Test it without the bot with `tests/MedicBot.VoiceLab`.
