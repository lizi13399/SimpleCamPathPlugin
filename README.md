# SimpleCamPathPlugin

[简体中文](README.zh-CN.md)

SimpleCamPathPlugin is a BepInEx camera-path editor for SimplePlanes 2. It lets you create camera moves from timed keyframes, preview them in game, follow scene objects, and save or load paths as JSON.

> This repository contains the plugin source. No published release package is documented here. The project currently targets .NET Framework 4.6 and references local game/Unity assemblies from `lib\`.

## Features

- Edit multiple camera paths and their keyframes in an in-game editor.
- Interpolate camera position, rotation, tilt, and field of view with Hold, Linear, Bezier, Easing, or Smooth interpolation.
- Use World frames for absolute positions, Follow frames for target-relative positions, and an optional independent Follow Orientation setting.
- Pick a target by hovering a visible collider and clicking it. Follow frames can also look at the target, apply position/rotation speed damping, and automatically adjust FOV.
- Use a final Floppy frame to carry camera velocity into a world-space deceleration.
- Save and load individual paths as JSON.

## Requirements

- SimplePlanes 2 with a working BepInEx 5 installation.
- A plugin DLL built for the game's compatible runtime and assemblies.
- For building from source: a .NET SDK that can target .NET Framework 4.6, NuGet access for the project packages, and the game/Unity reference DLLs expected under `lib\`.

The project file references `Game.dll`, `Jundroo.Common.dll`, `UnityEngine.dll`, `UnityEngine.UI.dll`, and `netstandard.dll` from `lib\`. Use assemblies that match the game version you are building against.

## Installation

### Install BepInEx

1. Locate the SimplePlanes 2 installation folder. In Steam, use **Library → SimplePlanes 2 → Manage → Browse local files**; for other launchers, use their game-folder option.
2. Download a [BepInEx 5 release](https://github.com/BepInEx/BepInEx/releases) that matches the game's platform, architecture, and Unity runtime. This plugin is built against the BepInEx 5 API; use the corresponding Mono package if the game uses Unity Mono.
3. Extract the package contents directly into the game folder, alongside the game executable. Do not place the extracted files inside an extra nested folder.
4. Launch the game once, then close it. Confirm that BepInEx created its `BepInEx\plugins\` folder and `BepInEx\LogOutput.log` file in the game folder.

### Install SimpleCamPathPlugin

1. Obtain `SimpleCamPathPlugin.dll` from [here](https://github.com/lizi13399/SimpleCamPathPlugin/releases/latest) or build `SimpleCamPathPlugin.dll`.
2. Copy the DLL into the BepInEx plugin folder:

   ```text
   <SimplePlanes 2 folder>\BepInEx\plugins\SimpleCamPathPlugin.dll
   ```

3. Start the game and check `BepInEx\LogOutput.log` for the `SimpleCamPathPlugin` load message if you need to confirm it loaded.

There is no plugin installer in this repository; install the plugin by placing its DLL in BepInEx's plugin directory.

## Getting started

1. Press **F7** to open the Camera Path Editor.
2. Under **Camera model**, choose a camera mode. **Gameplay** and **ForcedMatrix** use the selected game camera; **Cloned** creates a copy of it; **New** creates a separate camera using selected camera settings. **Off** restores the game camera.
3. If necessary, choose **Scan cameras** and select the camera to use.
4. Create or select a path. A path has a name, duration, and one or more keyframes. When the plugin camera is enabled, the initial game view is used to initialize a starting frame.
5. Move the playhead and use **Add at playhead** to capture another frame, or select a frame and choose **Capture camera** to replace its pose with the current camera pose.
6. Select a keyframe to edit its time, interpolation, position, direction, tilt, FOV, and target options. Use the timeline's **Play**, **Pause**, and **Stop** controls to preview the path.
7. Enter a filename in **Path file** and choose **Save** or **Load**. Loading adds the file as a path in the current editor session; saving writes the currently selected path.
8. Press **F7** again or close the editor. Choose **Off** to restore the normal game camera and controls.

### Camera modes

| Mode | Behavior |
| --- | --- |
| `Gameplay` | Applies the path to the selected game camera. |
| `ForcedMatrix` | Uses the selected game camera and explicitly sets its view matrix. |
| `Cloned` | Creates a camera copied from the selected game camera and disables the source camera while active. |
| `New` | Creates a separate camera initialized with key settings from the selected game camera. |
| `Off` | Disables the plugin camera and restores the game camera state. |

### Keyboard and mouse controls

Camera controls are active when the editor is open and focused, a plugin camera mode is enabled, and playback is not running. With a plugin camera mode enabled, they are also available while picking a target.

| Input | Action |
| --- | --- |
| **W / S** | Move forward / backward |
| **A / D** | Move left / right |
| **E / Q** | Move up / down |
| **Left Shift** | Use the faster movement speed |
| **Right mouse button + drag** | Look around |
| **X / Z** | Roll the camera |
| **= / -** | Decrease / increase FOV |
| **F7** | Toggle the editor; while playing, stops playback and opens the editor |
| **Esc** | Stop playback and open the editor, or cancel target picking |

The normal movement speed is 8 world units per second; holding Left Shift raises the speed limit to 200. Movement accelerates and decelerates rather than changing instantly.

### Keyframe and target options

- **World** stores an absolute world-space camera position.
- **Follow** stores position relative to a selected scene object. **Follow Orientation** optionally makes the direction target-relative as well.
- **Pick target with mouse** highlights a collider under the cursor. Left-click to select it; **Esc** cancels. The target is identified by its hierarchy path, so the corresponding object needs to exist in the loaded scene when using a Follow frame.
- **Look at selected target** aims the camera at the target. Optional automatic FOV uses a configured view height and smoothing time.
- **Floppy** is available only on the last keyframe. It carries the incoming world-space velocity and decelerates; **Keep previous velocity** controls whether that velocity is retained.
- **Interpolation** controls the motion between frames. Easing offers Sine, Quad, Cubic, Quart, Quint, Expo, and Circ easing types.

## Path files

Path files are JSON and are stored by default under:

```text
<BepInEx config folder>\SimpleCamPathPlugin\Paths\
```

For a typical installation this resolves to:

```text
<SimplePlanes 2 folder>\BepInEx\config\SimpleCamPathPlugin\Paths\
```

The editor adds `.json` when the filename has no extension. A relative filename is stored in this folder; the plugin also accepts an absolute path. Save often—paths are not automatically written when the game closes.

## Build from source

1. Install a .NET SDK and restore NuGet packages.
2. Make sure the required game/Unity DLL references exist under `lib\` and match the game installation you intend to use.
3. From the repository root, build:

   ```powershell
   dotnet build .\SimpleCamPathPlugin.csproj --configuration Release
   ```

4. The assembly is produced at `bin\Release\net46\SimpleCamPathPlugin.dll`. Copy that DLL to the BepInEx plugin folder described above.

## Troubleshooting

- **Plugin does not appear to load:** verify BepInEx is installed for the game, the DLL is inside its `BepInEx\plugins\` directory, and check `BepInEx\LogOutput.log`.
- **Build cannot resolve a game or Unity assembly:** check that the required DLLs are present under `lib\` and correspond to the game version being targeted.
- **BepInEx does not initialize:** check that the BepInEx package matches the game's platform, architecture, and Unity runtime, and that its files were extracted beside the game executable.
- **Target cannot be picked or followed:** picking requires a visible collider, and Follow frames need their target object to be present in the current scene.
- **Game controls seem captured while editing:** close the editor or toggle it with F7. The plugin intercepts game input while its focused editor or target picker is active.

## Project layout

- `Plugin.cs` — BepInEx entry point.
- `CameraPathController.cs` — camera lifecycle, path editing, playback, and target handling.
- `CameraPathWindow.cs` — in-game editor UI.
- `CameraPathInterpolation.cs` — keyframe interpolation and motion evaluation.
- `CameraPathStorage.cs` — JSON save/load.
- `SimpleCamPathPlugin.csproj` — target framework, dependencies, and assembly references.
