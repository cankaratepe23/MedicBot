using MedicBot.VoiceLab;

// See README.md.
return args switch
{
    ["check"] => MatchingChecks.Run(),
    ["match", var folder] => MatchingSimulation.Run(folder),
    ["hear", var model, var modelFolder, var wavFolder, var output] => Hearing.Run(model, modelFolder, wavFolder, output),
    ["score", var names, var jobs, .. var heard] => Scoring.Commands(names, jobs, heard),
    ["misses", var names, var jobs, var heard] => Scoring.Misses(names, jobs, heard),
    ["score-tracks", var names, .. var heard] => Scoring.Tracks(names, heard),
    ["split", var modelFolder, var wavs, var threshold] => Splitting.Run(modelFolder, wavs, float.Parse(threshold, System.Globalization.CultureInfo.InvariantCulture)),
    ["chain", var modelFolder, var names, var jobs, var wavs, var seconds] => Chain.RunAsync(modelFolder, names, jobs, wavs, int.Parse(seconds)).GetAwaiter().GetResult(),
    ["live", var channelId, var modelFolder, var seconds, .. var wavs] => Live.RunAsync(ulong.Parse(channelId), modelFolder, int.Parse(seconds), wavs).GetAwaiter().GetResult(),
    ["try", var channelId, var modelFolder, var names, var seconds] => Live.TryAsync(ulong.Parse(channelId), modelFolder, names, int.Parse(seconds)).GetAwaiter().GetResult(),
    ["listener", var channelId, var speakerId, var modelFolder, var seconds] => Live.RunProgramAsync(ulong.Parse(channelId), ulong.Parse(speakerId), modelFolder, int.Parse(seconds)).GetAwaiter().GetResult(),
    _ => Usage()
};

static int Usage()
{
    Console.WriteLine("""
                      check            Tests the matching rules with fixed examples
                      match <folder>   Damages the file names in a folder like a bad recognizer, and counts the right and wrong matches
                      hear <oayk|kulak|mihuai> <model folder> <wav folder> <output.tsv>
                                       Writes what the recognizer hears in each file (16 kHz, mono)
                      score <folder with track names> <jobs.json> <heard.tsv>...
                                       Counts the spoken commands that would have played the right track
                      misses <folder with track names> <jobs.json> <heard.tsv>
                                       Lists the commands that did not play the right track
                      score-tracks <folder with track names> <heard.tsv>...
                                       The same for the tracks themselves: many are real speech that says their own name
                      split <model folder> <wav folder> <threshold, 0 to 1>
                                       Which pieces of speech the detector finds, and what they say
                      chain <model folder> <folder with track names> <jobs.json> <wav folder> <seconds>
                                       Everything between Discord and the decision to play, in real time, with 8 people speaking
                      live <channel id> <model folder> <seconds> [wav files to speak]...
                                       Joins a test channel with the test bot, prints what it hears from everyone, and speaks
                      try <channel id> <model folder> <folder with track names> <seconds>
                                       For trying the voice commands yourself: joins a test channel, prints what it understands and
                                       which track MedicBot would play. Plays nothing and saves nothing
                      listener <channel id> <id of the speaker> <model folder> <seconds>
                                       The same with the real listener program, started like MedicBot starts it, for one speaker
                      """);
    return 2;
}
