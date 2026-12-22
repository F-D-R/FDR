# The AI model

Rate judges how sharp each photo is. Without the AI model it measures the sharpness at the camera's AF place, read from the RAW. With it, Rate measures at the eye of the animal the model finds, which does better, above all where the camera's AF area covered the whole bird or missed the eye. A photo on which the model finds no clear head is judged at the AF place. It takes about 5 seconds a photo, on the computer's own processor. Nothing is sent anywhere.

The model is a separate download, as it adds about 125 MB that whoever only imports and renames never needs, and it can be updated on its own.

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
2. Unzip the package into the model folder, its files straight into it, `model.json` among them. The model folder is the one set as Model folder on the Settings page's Rate tab, or, while that's empty, the default place: `%LOCALAPPDATA%\FDR\Model` on Windows, `~/.local/share/FDR/Model` on Linux.
3. The Rate tab then says "Installed", with the model's version, and Rate's first lines name it too.

Each computer has its own model folder: install the model on every computer that rates. "Use AI model" on the Rate tab turns it off on one computer, e.g. a slow one, without removing it.

## Updating and removing it

To update it, stop the web, delete the files in the model folder and unzip the new package there. To remove it, delete the files: Rate then measures at the camera's AF place again.

## When it can't be used

The Rate tab and Rate's first lines say why, e.g. the package is for another system, a file is missing, or it needs a newer version of the program. Rate then measures at the camera's AF place. Delete the files in the model folder and unzip the right package there again.

## What's in it

- `model.onnx`: DINOv2's small model (Meta, Apache 2.0), as it was published, which describes what each part of a picture shows.
- The learned files, numbers learned on top of the model from photos, which fit only this model: `head.bin`, `eye.bin` and `outline.bin` find the animal's head, its eye and its outline, `frame.bin` helps search the whole picture, and `parts.bin` compares poses. They hold no pixels, names, places or times of the photos they were learned from.
- ONNX Runtime's library (Microsoft, MIT), which runs the model: `onnxruntime.dll` on Windows, `libonnxruntime.so` on Linux.
- `model.json`: the package's version, the system it's for, the learned files' format, ONNX Runtime's version and each file's fingerprint, so files of two packages mixed by mistake are refused.
- DINOv2's and ONNX Runtime's licences, ONNX Runtime's third-party notices, and a README.
