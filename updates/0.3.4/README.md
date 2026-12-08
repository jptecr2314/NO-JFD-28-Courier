# JFD-28 Courier family 0.3.4 Balanced

Damage now opens up the airframe in stages. As a section loses health, new holes and tears reveal the structure and service panels underneath. The JFD-28 Courier, BG-280 Bastion and AAC-29 each have their own wing and fuselage panel textures.

- **Exterior damage.** Thin metal edges fold into tears, with soot concentrated around the openings. Wing panel markings read correctly on both sides.
- **Damage processing.** Preparing the cuts and soot runs in the background. Unity applies the mesh and material updates across frames, and each section displays its tear, edges and soot together.
- **In-game checks at 1440p High.** The AAC-29 and Courier were checked down to 30% section health, and the Bastion to 60%. In two like-for-like AAC-29 comparisons, the first damage stage reduced the peak time of the visual routine from 5.11 to 1.88 ms and from 5.84 to 2.36 ms. Total frame times varied, including with intact aircraft. The Bastion’s first soot-material lookup reached 6.09 ms. These runs exercised one aircraft at a time.

## Install

This cumulative single-player update requires Nuclear Option 0.34.6, BepInEx, Blueprinter, HeavyHangar and the original family bundle and airframe data. You can update directly from 0.3.3, 0.3.3.5, 0.3.3.6, 0.3.3.7 or 0.3.3.8. For a fresh install, start with the [0.3.3 base package](https://github.com/jptecr2314/NO-JFD-28-Courier/releases/tag/v0.3.3).

Close the game, extract the update ZIP, then run this from the extracted folder. The installer checks the base files and backs up the plugin files it replaces.

~~~powershell
.\Install.ps1 -GamePath "C:\Path\To\Nuclear Option"
~~~

See VALIDATION.json for build hashes and game checks. Full credits are in THIRD_PARTY_NOTICES.md. This update received AI assistance.

## Reproduce the runtime DLLs

Run Build.ps1 with GamePath, OutputDirectory, CompilerPath (Roslyn net472 csc.exe), BundlePath (JFD-28 Courier_0.3.0.nobp), and DataDll (SuperheavyAirframeData.dll). The build checks the original inputs and verifies both output DLLs against VALIDATION.json.
