## Flight Recorder

A simple recorder to record and replay flight in Microsoft Flight Simulator.

![Screenshot](Assets/Screenshot.png)

### Downloads

You can get the tool from our GitHub Releases (https://github.com/nguyenquyhy/Flight-Recorder/releases) or FlightSim.to (https://flightsim.to/file/8163/flight-recorder).

### Features

- Record and replay in the sim
- Change replaying speed
  - NOTE: when speeding up, your computer might not be able to load scenery fast enough and that will negatively affect frame rate.
- Save recording into a file and load it on another computer
- Export the recorded data into CSV for further analysis
- Quickly jump to any place in your recording (you have to Pause Replay first)

Notes: The tool records this list of variables from SimConnect [Structs.cs](FlightRecorder.Client.SimConnectMSFS/Structs.cs) for each sim frame. Some of them are only for analysis and display and don't affect replay.

## VR panel (MSFS toolbar)

A panel in the simulator's toolbar, usable in VR: tape-recorder controls (record, play, pause, stop, rewind, fast forward), a timeline that can be dragged during a replay, speed, repeat, trim, save and load. Flight Recorder must be running on the same PC.

- Recordings are saved to and listed from the default save folder (set in the "Shortcut keys" window), or `Documents\Flight Recorder`. Loading lists that folder and `Documents\Flight Recorder`.
- Confirmations are asked in the panel, never in a Windows dialog.
- "Replay as AI" and CSV/KML export remain in the desktop window only.
- The panel can be tried in a desktop browser at http://127.0.0.1:39127/.

"Start with MSFS" in the application window adds it to the simulator's `exe.xml` (a copy of the previous file is kept next to it), so it starts minimized with the simulator.

Flight Recorder closes itself when the simulator is closed. A recording not yet saved is saved first, in the default save folder.

### Install

1. Build the application: `dotnet publish FlightRecorder.Client -c Release -o artifacts\FlightRecorder` (needs the MSFS SDK; set `MSFS_SDK` if it is not in the default folder).
2. Build the toolbar package: `powershell -ExecutionPolicy Bypass -File scripts\Build-MsfsPanel.ps1`. Add `-Recompile` (MSFS running) only after editing `msfs-panel\package\PackageSources`.
   If the command line tool produces nothing, build in the simulator instead: in Developer mode, File > Open project, pick a copy of `msfs-panel\package\flightrecorder-ingamepanel.xml`, Build All (it can freeze the simulator for several minutes; do not save the project), copy the resulting `InGamePanel_FlightRecorder.spb` into `msfs-panel\prebuilt`, then run the script without `-Recompile`.
3. Copy `artifacts\msfs-panel\flightrecorder-ingamepanel` into the Community folder and restart MSFS.

### Current Limitations and Other Notes

- When starting a replay, your aircraft might be teleported to a far away location which doesn't have loaded terrain. This means the ground can jump up/down really quickly and you might get a crash (not CTD) due to damaged landing gear. Disable crash detection might be a good idea if you frequently replay your flight.
- I don’t know a reliable way to tell if an engine is running or not, so this tool does not auto-start the engine (because it doesn’t know when). Hence, you should start recording/replaying when engine is already running (or the aircraft will move without a running engine) and stop recording before turning off the engine (not really a problem, but the tool might not shut the engine down for you). Not doing that won't prevent you from replaying or using any features, but replay can look like your aircraft is powered by magic ;).
- Replay looks weird when turning on the ground. I’m not so sure what is happening there yet.
- To prevent fighting with MSFS own calculation, the tool sends freeze command when you start replay and unfreeze when you stop replay. 
This means replaying might conflict with other tools leverating the same freeze feature (e.g. YourControl when you are not in control, other replay tools).

### Issues

Please report any issues or feature request in GitHub Issues https://github.com/nguyenquyhy/Flight-Recorder/issues. 