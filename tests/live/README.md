# Live test

Checks the deployed bot the way a user does: join voice, play a sound, and compare what was heard with the original file.
Use it after a deploy that changes playing, joining or the web UI. Everything else belongs in `tests/MedicBot.Harness`.

It needs two browser tabs that are signed in: Discord, and the web UI. Claude runs it in its built-in browser.
Run only in a test channel, and keep the number of messages small: this uses a real account.

1. Discord tab: run `fingerprint.js`, then `discord-tab.js`. Then join the voice channel, muted.
2. Web UI tab: run `fingerprint.js`, then `web-ui-tab.js`, then `await live.prepare()`.
3. Discord tab: `await live.listen()`
4. Play something: `await live.press('bad dm')` in the web UI tab, or `*play` in Discord.
5. After the sound has ended, in the Discord tab: `await live.hear()`
6. Web UI tab: `await live.judge('bad dm', fingerprint)` with the fingerprint from step 5. `rightSound` must be true, and
   `heardSeconds` close to `originalSeconds`. If it is more than 0.2 s shorter, something was cut off.

To test the first sound after joining, send `*leave` before step 3. Reloading a page removes the scripts.
Packet loss on the way to this PC makes sounds look a little longer or shorter, so repeat a test before you trust a small difference.

Leave the voice channel with `document.querySelector('button[aria-label="Disconnect"]').click()` in the Discord tab, and
never by clicking at a position: the list moves, and the next click joins another channel.
