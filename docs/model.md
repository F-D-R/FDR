# The AI model

Measure judges how sharp each photo is. Without the AI model it measures the sharpness at the camera's AF place, read from the RAW. With it, it measures at the eye of the animal the model finds, which does better, above all where the camera's AF area covered the whole bird or missed the eye. If the head there isn't clear, or its eye isn't sharp and there are other animals in the picture, Measure searches the whole picture for other heads, and the sharpest clear one decides. A photo on which the model finds no clear head is Trash if another photo of its burst shows one where the camera focused; else, as with a landscape, it's judged at the AF place. It takes about 4 seconds a photo on the computer's processor, or about 2 seconds on a separate graphics card, longer where the whole picture is searched. Nothing is sent anywhere.

The model is a separate download, as it adds about 160 MB that whoever only imports and renames never needs, and it can be updated on its own.

## Getting it

No package is published yet. Each version will be on the repository's [Releases](https://github.com/F-D-R/FDR/releases) page, e.g. `model-1`, with one zip for each system:

| Zip | For |
|---|---|
| `model-1-win-x64.zip` | Windows on an Intel or AMD processor |
| `model-1-win-arm64.zip` | Windows on an ARM processor |
| `model-1-linux-x64.zip` | Linux on an Intel or AMD processor |
| `model-1-linux-arm64.zip` | Linux on a 64-bit ARM processor |

Each zip has its SHA-256 beside it, to check the download.

## Installing it

1. Stop the web if it's running: on Windows, the model's files can't be replaced while it uses them.
2. Unzip the package into the model folder, its files straight into it, `model.json` among them. The model folder is the one set as Model folder on the Settings page's Measure tab, or, while that's empty, the default place: `%LOCALAPPDATA%\FDR\Model` on Windows, `~/.local/share/FDR/Model` on Linux.
3. The Measure tab then says "Installed", with the model's version, and Measure's first lines name it too.

Each computer has its own model folder: install the model on every computer that measures. "Use AI model" on the Measure tab turns it off on one computer, e.g. a slow one, without removing it.

## The graphics card

The model runs on the computer's separate graphics card if there is one, as that takes about a third of the time. Measure's first lines name the card, or say why the processor is used instead:

- "Use the graphics card" is turned off on the Measure tab. It's on by default.
- The computer has no separate graphics card. The graphics built into most processors, e.g. Intel's UHD Graphics, isn't used, as it's slower than the processor itself.
- The model folder has no files for a graphics card (see [What's in it](#whats-in-it)).
- The card can't be used, e.g. because of its driver. Measure warns about it, and goes on with the processor also when the card stops working during a run. The error is in the details.

Of two separate cards the faster one is used. On Linux only NVIDIA's cards are recognized as separate ones, and Vulkan's library, `libvulkan.so.1`, has to be installed. The graphics card hasn't been tried on Linux yet.

On Windows, one of Microsoft's files writes a line of its own on the command line when the card is opened: "Info: [AgilitySDK] Developer Mode is not enabled; skipping Agility SDK device factory creation." It isn't an error, and there's nothing to turn on.

## Updating and removing it

To update it, stop the web, delete the files in the model folder and unzip the new package there. The photos measured with the older model keep their measurements, and Measure says how many there are. "Measure again" on the Measure page, or `-force` on the command line, measures them with the new one, and can be stopped and gone on with later.

To remove it, delete the files: the sharpness is then measured at the camera's AF place again.

## When it can't be used

The Measure tab and Measure's first lines say why, e.g. the package is for another system, a file is missing, or it needs a newer version of the program. The sharpness is then measured at the camera's AF place. Delete the files in the model folder and unzip the right package there again.

## What's in it

- `model.onnx`: DINOv2's small model (Meta, Apache 2.0), as it was published, which describes what each part of a picture shows.
- The learned files, numbers learned on top of the model from photos, which fit only this model: `head.bin`, `eye.bin` and `outline.bin` find the animal's head, its eye and its outline, `frame.bin` helps search the whole picture, and `parts.bin` compares poses. They hold no pixels, names, places or times of the photos they were learned from.
- ONNX Runtime's library (Microsoft, MIT), which runs the model: `onnxruntime.dll` on Windows, `libonnxruntime.so` on Linux.
- ONNX Runtime's add-on for graphics cards (Microsoft, MIT): on Windows `onnxruntime_providers_webgpu.dll`, with Microsoft's DirectX Shader Compiler, `dxcompiler.dll`, which it needs; on Linux `libonnxruntime_providers_webgpu.so`. A package can be without them: the model runs on the processor then.
- `model.json`: the package's version, the system it's for, the learned files' format, ONNX Runtime's version and each file's fingerprint, so files of two packages mixed by mistake are refused.
- DINOv2's and ONNX Runtime's licences, ONNX Runtime's third-party notices, and a README.
