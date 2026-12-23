{NAME} Launcher
===============
Patch {VERSION}
Server {SERVER}

What you need
- Windows 10 or 11.
- The Firefall 1.7 client (prod-1962, the last Steam build). The launcher does not include the game:
  it patches your existing install.

Play
1. Run PIN-Launcher.exe. There is nothing to install.
2. Check the Firefall folder. It is found automatically when possible; otherwise choose it.
3. Click "Install and play". The first time, the launcher:
   - backs up every file it replaces into <Firefall folder>\_PIN_Backup\
   - copies the patch files and the CraftPin and MPU addons (Documents\Firefall\Addons)
   - changes 8 bytes of FirefallClient.exe (Steam check, anti-cheat check, server redirect)
4. Create your account from the game's login screen.

Go back to the original game
Click "Restore original game". Every backed-up file goes back, the files and addons added by the patch are
removed, and FirefallClient.exe gets its original fingerprint back (checked with SHA-256). You can install
the patch again at any time.

Change server
Type the new address in the launcher and click Play. The game configuration is rewritten for you.

If something goes wrong
- "Unsupported game version": your client is not the prod-1962 build, so the launcher won't touch it.
- "Windows blocked the change": accept the offer to restart the launcher as administrator.
- "Server unreachable": the server is offline or the address is wrong.
- Activity log: link at the bottom of the launcher, also saved to %LOCALAPPDATA%\PIN Launcher\launcher.log
- Privacy policy and terms: links at the bottom of the launcher.

Your login and password travel unencrypted (HTTP) between the game and the server, a limit of the 2015
client. Don't reuse a password you use anywhere else.

Fonts: Unbounded and Geist, SIL Open Font License 1.1.
