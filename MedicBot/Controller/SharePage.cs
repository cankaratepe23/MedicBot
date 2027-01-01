using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace MedicBot.Controller;

/// <summary>
///     The public page of a shared sound. Everything is in this one file, because only addresses under /s/ reach the bot,
///     and the page must not load anything from elsewhere.
/// </summary>
public static class SharePage
{
    // Leaves letters like "ş" as they are. The characters that mean something in HTML are still encoded.
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    /// <param name="audioPath">Relative to the page.</param>
    /// <param name="url">The full address of the page, which previews in chat apps need.</param>
    /// <param name="nonce">Only styles and scripts with this are allowed to run.</param>
    public static string Render(string name, string audioPath, string url, string nonce)
    {
        name = Encoder.Encode(name);
        audioPath = Encoder.Encode(audioPath);
        url = Encoder.Encode(url);
        return Layout(name, nonce, $"""
            <meta name="description" content="Listen to this sound from the MedicBot soundboard.">
            <meta property="og:type" content="website">
            <meta property="og:site_name" content="MedicBot">
            <meta property="og:title" content="{name}">
            <meta property="og:description" content="Listen to this sound from the MedicBot soundboard.">
            <meta property="og:url" content="{url}">
            <meta property="og:audio" content="{url}/audio">
            <meta name="twitter:card" content="summary">
            """, $"""
            <h1>{name}</h1>
            <audio id="audio" src="{audioPath}" preload="metadata" controls></audio>
            <div id="player" hidden>
              <button id="play" type="button" aria-label="Play">
                <svg viewBox="0 0 24 24" aria-hidden="true"><path id="icon" d="{PlayIcon}"/></svg>
              </button>
              <input id="seek" type="range" min="0" max="1000" value="0" step="1" aria-label="Position">
              <div class="times"><span id="now">0:00</span><span id="length"></span></div>
            </div>
            <p id="problem" role="alert" hidden>This sound can't be played here. You can still download it.</p>
            <a class="download" href="{audioPath}?download=true">Download</a>
            """, Script);
    }

    public static string RenderNotFound(string nonce)
    {
        return Layout("This link does not work any more", nonce, "", """
            <h1>This link does not work any more</h1>
            <p class="hint">The sound was deleted, or the person who shared it took the link back.</p>
            """, "");
    }

    public static string RenderProblem(string nonce)
    {
        return Layout("Something went wrong", nonce, "", """
            <h1>Something went wrong</h1>
            <p class="hint">The sound can't be loaded right now. Please try again later.</p>
            """, "");
    }

    private const string PlayIcon = "M8 5.1v13.8a.8.8 0 0 0 1.2.7l11-6.9a.8.8 0 0 0 0-1.4l-11-6.9A.8.8 0 0 0 8 5.1z";
    private const string PauseIcon = "M7 5h3.5v14H7zM13.5 5H17v14h-3.5z";

    private static string Layout(string title, string nonce, string head, string main, string script) => $"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{title} - MedicBot</title>
        <meta name="robots" content="noindex, nofollow">
        <meta name="color-scheme" content="dark">
        <meta name="theme-color" content="#1a1226">
        {head}
        <link rel="icon" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'%3E%3Ccircle cx='12' cy='12' r='12' fill='%23ffc533'/%3E%3Cpath d='M9.5 7v10l8-5z' fill='%232a1c00'/%3E%3C/svg%3E">
        <style nonce="{nonce}">{Style}</style>
        </head>
        <body>
        <main>
        {main}
        </main>
        <footer>From the MedicBot soundboard</footer>
        {(script == "" ? "" : $"<script nonce=\"{nonce}\">{script}</script>")}
        </body>
        </html>
        """;

    private const string Style = """

        * { box-sizing: border-box; }
        [hidden] { display: none !important; }
        html { -webkit-text-size-adjust: 100%; }
        body {
          min-height: 100vh; min-height: 100dvh; margin: 0; padding: 24px 16px;
          display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 20px;
          background: #1a1226; color: #f6f0fc; font: 16px/1.5 system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
        }
        main {
          width: 100%; max-width: 420px; padding: 36px 28px 24px;
          display: flex; flex-direction: column; align-items: center; gap: 28px;
          background: #251a36; border-radius: 14px; text-align: center;
        }
        h1 { margin: 0; font-size: 1.6rem; line-height: 1.25; overflow-wrap: anywhere; text-wrap: balance; }
        p { margin: 0; }
        audio { width: 100%; }
        #player { width: 100%; }
        #play {
          width: 128px; height: 128px; margin: 0 auto 28px; padding: 0;
          display: grid; place-items: center; border: 0; border-radius: 50%; cursor: pointer;
          background: #ffc533; color: #2a1c00; transition: transform .12s ease-out; touch-action: manipulation;
        }
        #play:active { transform: scale(.95); }
        #play svg { width: 60px; height: 60px; fill: currentColor; }
        #seek {
          --done: 0%;
          -webkit-appearance: none; appearance: none; display: block; width: 100%; height: 32px; margin: 0; cursor: pointer;
          background: linear-gradient(to right, #ffc533 var(--done), #46355f var(--done)) center / 100% 4px no-repeat;
          touch-action: none;
        }
        #seek::-webkit-slider-runnable-track { height: 32px; background: none; }
        #seek::-webkit-slider-thumb { -webkit-appearance: none; width: 14px; height: 14px; margin-top: 9px; border-radius: 50%; background: #ffc533; }
        #seek::-moz-range-track { background: none; }
        #seek::-moz-range-thumb { width: 14px; height: 14px; border: 0; border-radius: 50%; background: #ffc533; }
        .times { display: flex; justify-content: space-between; font-size: .85rem; font-variant-numeric: tabular-nums; }
        .times, .hint, footer, .download { color: #b9a9cf; }
        .download { padding: 8px 16px; border-radius: 14px; text-underline-offset: 3px; }
        .download:hover { color: #f6f0fc; }
        :focus-visible { outline: 2px solid #f6f0fc; outline-offset: 3px; }
        footer { font-size: .85rem; }
        @media (prefers-reduced-motion: reduce) { #play { transition: none; } }

        """;

    // Without JavaScript the browser's own player stays.
    private const string Script = $$"""

        const byId = id => document.getElementById(id);
        const audio = byId('audio'), play = byId('play'), seek = byId('seek');
        const time = seconds => `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, '0')}`;
        const hasLength = () => audio.duration > 0 && audio.duration < Infinity;
        let isSeeking = false, frame = 0;

        function show() {
          const done = hasLength() ? audio.currentTime / audio.duration : 0;
          if (!isSeeking) seek.value = done * 1000;
          seek.style.setProperty('--done', `${seek.value / 10}%`);
          seek.setAttribute('aria-valuetext', time(audio.currentTime));
          byId('now').textContent = time(audio.currentTime);
          byId('length').textContent = hasLength() ? time(Math.round(audio.duration)) : '';
        }

        // Short sounds are over before the browser reports the time twice.
        function follow() {
          show();
          frame = audio.paused ? 0 : requestAnimationFrame(follow);
        }

        function showState() {
          play.setAttribute('aria-label', audio.paused ? 'Play' : 'Pause');
          byId('icon').setAttribute('d', audio.paused ? '{{PlayIcon}}' : '{{PauseIcon}}');
          cancelAnimationFrame(frame);
          follow();
        }

        function fail() {
          byId('player').hidden = true;
          byId('problem').hidden = false;
        }

        play.addEventListener('click', () => {
          if (audio.paused) audio.play().catch(e => { if (e.name === 'NotSupportedError') fail(); });
          else audio.pause();
        });
        seek.addEventListener('input', () => {
          isSeeking = true;
          if (hasLength()) audio.currentTime = seek.value / 1000 * audio.duration;
          show();
        });
        seek.addEventListener('change', () => { isSeeking = false; });
        for (const name of ['play', 'pause', 'ended']) audio.addEventListener(name, showState);
        for (const name of ['loadedmetadata', 'durationchange', 'timeupdate', 'seeked']) audio.addEventListener(name, show);
        audio.addEventListener('error', fail);
        audio.controls = false;
        audio.hidden = true;
        byId('player').hidden = false;
        show();
        if (audio.error) fail();

        """;
}
