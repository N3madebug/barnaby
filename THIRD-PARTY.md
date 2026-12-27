# Parts made by others

None of these are in this repository. `setup.ps1` downloads them from their makers.

| Part | Used for | License |
| --- | --- | --- |
| [Vosk 0.3.38](https://github.com/alphacep/vosk-api) | Quick listening | Apache 2.0 |
| [vosk-model-small-en-us-0.15](https://alphacephei.com/vosk/models) | Quick listening | Apache 2.0 |
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp) | Careful listening | MIT |
| [Whisper small.en](https://huggingface.co/ggerganov/whisper.cpp) | Careful listening | MIT |
| [Piper 2023.11.14-2](https://github.com/rhasspy/piper) | Talking | MIT; it includes espeak-ng, which is GPL 3.0 |
| [northern_english_male voice](https://huggingface.co/rhasspy/piper-voices) | Talking | Voice files MIT; made from [recordings](http://www.openslr.org/83/) under CC BY-SA 4.0 |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) | Running the AI | MIT |
| [Qwen2.5-1.5B-Instruct](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF) | The AI (`-Brain small`) | Apache 2.0 |
| [Qwen2.5-3B-Instruct](https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF) | The AI (`-Brain large`) | Qwen Research License: **non-commercial use only** |

If Windows has no Visual C++ runtime installed, setup copies the needed files from the Microsoft package already on the PC.

Other Piper voices work too: put the `.onnx` and `.onnx.json` files in `app\voices`. Check each voice's model card first, since some don't allow commercial use.

While running, Barnaby asks [Open-Meteo](https://open-meteo.com) for the weather (data under CC BY 4.0; its free service is for non-commercial use) and [Wikipedia](https://www.wikipedia.org) for look-ups (text under CC BY-SA 4.0).
