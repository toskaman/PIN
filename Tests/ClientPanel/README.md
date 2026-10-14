# MPU panel harness

Drives `client/Addons/MPU/MPU.lua` outside the game to check the one property that cannot be
eyeballed: that the nanoprinter panel does not grow while it is open.

The client's `RowScroller:Reset()` hands a row's widget back **without destroying it** — it only
unfosters it into a hidden group. A panel that creates a fresh widget per row per render therefore
leaks every row it has ever drawn, and with a catalogue of 1 348 prints that is a client that
eventually falls over. `MPU.lua` pools its row widgets instead; this proves it.

```
python3 Tests/ClientPanel/run_mpu_harness.py          # must pass
MPU_NOPOOL=1 python3 Tests/ClientPanel/run_mpu_harness.py   # must fail
```

The harness feeds the panel a catalogue the size of the real one, expands every category, then
runs sixty polls while clicking rows and toggling categories the way a session does — through the
handlers the scroller binds, so the real click path is exercised. It then checks the live widget
count is flat and within what the render budget allows.

The second command puts back the old behaviour and must fail; a check that cannot fail is worth
nothing. It reports roughly 85 000 live widgets against 1 300.

Requires `lupa` (`pip install lupa`). `mpu_stubs.lua` holds the fake client API, including the
detail that matters: `Reset()` keeps the widgets alive, and `RemoveWidget` destroys a subtree.
