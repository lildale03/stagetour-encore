ENCORE - custom songs for Stage Tour
====================================
Play Clone Hero songs (guitar, groove/bass, drums, vocals) in Stage Tour.
Fan-made and unofficial; not affiliated with RedOctane Games.
Tested with Stage Tour v0.4 (Steam, Windows).

No songs are included - bring your own Clone Hero charts.


OPTION A - AUTOMATIC INSTALL (recommended)
------------------------------------------
1. Extract this whole zip somewhere (e.g. your Downloads folder).
2. Close Stage Tour.
3. Double-click "Install Encore.bat".
   It finds Stage Tour through Steam or the Xbox app (Microsoft Store),
   asks you to confirm, and copies the files.
   (Windows may warn about running a downloaded file; choose "More info" > "Run anyway".
   The script is plain text in the "scripts" folder if you want to read it first.)
4. Put song folders in Stage Tour's "CustomSongs" folder.
5. Launch Stage Tour. See "FIRST LAUNCH" below.


OPTION B - MANUAL INSTALL (no scripts)
--------------------------------------
1. Extract this whole zip somewhere.
2. Close Stage Tour.
3. Open the Stage Tour folder:
   Steam: right-click Stage Tour > Manage > Browse local files.
          You should see StageTour.exe in it.
   Microsoft Store: Xbox app > Stage Tour > ... > Manage > Files > Browse.
          This is the "Content" folder, usually C:\XboxGames\Stage Tour\Content.
          You should see ProjectRebirth.exe in it.
4. Open the "game" folder from this zip. Select EVERYTHING inside it
   (Ctrl+A) and copy it into the Stage Tour folder. If Windows asks,
   choose "Replace the files in the destination".
5. When you're done, the Stage Tour folder should contain:
       StageTour.exe            (already there; ProjectRebirth.exe on Microsoft Store)
       winhttp.dll              (new)
       doorstop_config.ini      (new)
       .doorstop_version        (new)
       dotnet\                  (new)
       BepInEx\                 (new - contains core\ and plugins\Encore\)
       CustomSongs\             (new - put your songs here)
6. Launch Stage Tour. See "FIRST LAUNCH" below.


FIRST LAUNCH
------------
The first launch after installing takes 2-5 MINUTES and needs an internet
connection. A black console window shows BepInEx setting itself up - let it
finish. Later launches are normal speed and the console stays hidden.
The same slow launch happens once after every Stage Tour update.


ADDING SONGS
------------
Copy Clone Hero song folders into STAGE TOUR\CustomSongs. Each song folder needs
notes.mid or notes.chart, song.ini, and its audio (.ogg/.opus/.mp3/.wav/.flac).
Sub-folders are fine. To use an existing Clone Hero library instead, edit
BepInEx\config\com.encore.stagetour.cfg and set SongFolders to its path.
In game, press F8 then 1 to refresh the song list after adding songs.


IN GAME
-------
- Custom songs appear in the music library with the official ones.
- Filter > Genre > "Custom Songs" shows only custom songs.
- F8 opens the Encore menu (refresh songs, miss sounds, always show lyrics, previews, ...).


UNINSTALL
---------
Automatic: double-click "Uninstall Encore.bat".
Manual:    delete STAGE TOUR\BepInEx\plugins\Encore.
           To remove the mod loader too, also delete winhttp.dll,
           doorstop_config.ini, .doorstop_version, the dotnet folder and the
           BepInEx folder. Your CustomSongs folder is never deleted for you.
If anything seems off afterwards, use Steam > Stage Tour > Properties >
Installed Files > Verify integrity of game files. On the Microsoft Store
version, use Xbox app > Stage Tour > ... > Manage > Files > Verify and repair.


GOOD TO KNOW
------------
- Online: score uploads are blocked for custom songs. Don't pick custom songs
  in online lobbies (other players don't have them). Mods are used at your own
  risk; playing custom songs offline is the safest choice.
- Antivirus: BepInEx loads through winhttp.dll, which some antivirus tools flag.
  That's expected for Unity mod loaders.
- Game updates can break Encore until a new version is released.
- Problems? Close the game and attach BepInEx\LogOutput.log to a GitHub issue.
