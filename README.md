<div align="center">

# SwarmUI Omnichar Trainer

**Train LoRAs on your own GPU from a SwarmUI tab.**

Build a dataset, auto-caption it and train a LoRA for Z-Image, Krea 2, FLUX.1, FLUX.2 klein or
MOSS-Image. Everything runs locally, with no account.

[**Install**](#installation) ·
[**Train a LoRA**](#train-a-lora) ·
[**SwarmUI Omnichar**](https://github.com/omnichar/SwarmUI-Omnichar) ·
[**Omnichar Studio**](https://github.com/omnichar/OmniChar)

[![Website][website-shield]][website-url]
[![License: MIT][license-shield]][license-url]
[![Python 3.10+][python-shield]][python-url]
[![SwarmUI extension][swarm-shield]][swarm-url]
<br>
[![Discord][discord-shield]][discord-url]
[![Reddit][reddit-shield]][reddit-url]

<img width="1600" alt="The Omnichar Trainer tab after a finished run" src="docs/trainer-tab.png" />

</div>

[website-shield]: https://img.shields.io/badge/Website-omnichar.org-blue?style=flat
[website-url]: https://omnichar.org
[license-shield]: https://img.shields.io/badge/License-MIT-blue?style=flat
[license-url]: LICENSE
[python-shield]: https://img.shields.io/badge/Python-3.10%2B-blue?style=flat&logo=python&logoColor=white
[python-url]: https://www.python.org/downloads/
[swarm-shield]: https://img.shields.io/badge/SwarmUI-extension-blue?style=flat
[swarm-url]: https://github.com/mcmonkeyprojects/SwarmUI
[discord-shield]: https://img.shields.io/badge/Discord-Join%20the%20community-5865F2?logo=discord&logoColor=white&style=flat
[discord-url]: https://discord.gg/cSUS88VdY9
[reddit-shield]: https://img.shields.io/badge/Reddit-r%2Fomnichar-FF4500?logo=reddit&logoColor=white&style=flat
[reddit-url]: https://www.reddit.com/r/omnichar/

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

| Model | Base options |
| --- | --- |
| Z-Image | De-Turbo, or Turbo with a training adapter |
| Krea 2 | RAW (recommended), or Turbo with a training adapter |
| FLUX.1 | dev (non-commercial licence) |
| FLUX.2 klein | Base 4B (recommended), or Base 9B (needs about 22 GB) |
| MOSS-Image | SFT or Base, each in int8 (recommended) or bf16 |

Omnichar Studio also trains MiniMax H3 and LTX-2.5 LoRAs, but those learn from video clips, which
this tab cannot upload. A full run has been tested here on FLUX.2 klein.

Swarm frees its ComfyUI VRAM before a run starts. Don't generate during a run, because both need
the GPU. You can export checkpoints mid-run.

A 300-step FLUX.2 klein run on 26 skin-texture images, the same seeds without (top) and with
(bottom) the LoRA:

<img width="768" alt="The same seeds without and with the trained LoRA" src="docs/trained-lora.jpg" />

## Security

- The engine listens on `127.0.0.1` only. The browser never talks to it directly. Every call goes
  through Swarm, which checks your Swarm permissions and forwards only a fixed list of training
  calls.
- Swarm does not forward calls that take a server path or download from a URL. The base-model
  download only fetches the engine's own fixed list of files.
- Uploads must be PNG, JPEG or WebP, up to 32 MB each.

## Known issue

After the FLUX.2 klein base is downloaded, the Z-Image base can wrongly show as ready, because the
engine counts any file in its `diffusion_models` folder. Check that the Z-Image files are present
before training Z-Image.

## License

MIT.
