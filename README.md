<div align="center">

# SwarmUI Omnichar Trainer

**Train LoRAs on your own GPU from a SwarmUI tab.**

Build a dataset, auto-caption it, and train a LoRA for Z-Image, FLUX.2 klein or Krea 2. Results
land in `Models/Lora/Omnichar`, ready for Swarm's LoRA picker. Everything runs locally.

[![License: MIT][license-shield]][license-url]
[![SwarmUI extension][swarm-shield]][swarm-url]

<img width="1600" alt="The Omnichar Trainer tab after a finished run" src="docs/trainer-tab.png" />

</div>

[license-shield]: https://img.shields.io/badge/License-MIT-blue?style=flat
[license-url]: LICENSE
[swarm-shield]: https://img.shields.io/badge/SwarmUI-extension-blue?style=flat
[swarm-url]: https://github.com/mcmonkeyprojects/SwarmUI

This is separate from [SwarmUI Omnichar](https://github.com/omnichar/SwarmUI-Omnichar), the
character extension, because it installs a multi-GB training engine. Each works without the other.

## Installation

```bash
cd SwarmUI/src/Extensions
git clone https://github.com/omnichar/SwarmUI-Omnichar-Trainer
```

Then rebuild Swarm by running its update script, or launching with `launch-dev`. You need Python
3.10 or newer on PATH.

## Train a LoRA

The tab needs the `omnichar_train` permission, which power users have by default.

1. **Install trainer**: creates a Python venv in `dlbackend/omnichar` and installs
   [`omnichar-core`](https://pypi.org/project/omnichar-core/). The download is several GB.
2. **Start trainer**: runs the engine on a random port, bound to `127.0.0.1` only.
3. **Dataset**: create one and add 10 to 30 images, then auto-caption them or write the captions
   yourself.
4. **Train**: pick a model. If its base weights are missing, click **Download base model**. Then
   click **Start training**.

Before a run starts, Swarm frees its ComfyUI VRAM; avoid generating while a run is going, because
both need the GPU. Checkpoints can be exported mid-run.

A 300-step FLUX.2 klein run on 26 skin-texture images, the same seeds without (top) and with
(bottom) the LoRA:

<img width="768" alt="The same seeds without and with the trained LoRA" src="docs/trained-lora.jpg" />

## Security

- The engine listens on `127.0.0.1` only. The browser never talks to it directly: every call goes
  through Swarm, is checked against your Swarm permissions, and is limited to a fixed list of
  training calls.
- Calls that take a server path or download from a URL are not exposed. The base-model download
  only fetches the engine's own fixed list of files.
- Uploads must be PNG, JPEG or WebP, up to 32 MB each.

## Known issue

After the FLUX.2 klein base is downloaded, the Z-Image base can wrongly show as ready, because the
engine counts any file in its `diffusion_models` folder. Check that the Z-Image files are present
before training Z-Image.

## License

MIT.
