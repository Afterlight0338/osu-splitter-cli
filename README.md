# osu-splitter-cli

Like [osu-splitter](https://github.com/cfxosu/osu-splitter), but works on osu!lazer and is CLI based.

The command is as simple as `osu-splitter -number-of-parts` and it auto detects what's playing on lazer. It creates a new mapset "-new", this way it won't add practice diffs into the actual mapset instead.

Supports all game modes: **standard**, **taiko**, **catch**, and **mania**.

---

## Installation

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download)
- [osu!lazer](https://github.com/ppy/osu)

### Install

```bash
git clone https://github.com/Afterlight0338/osu-splitter-cli.git
cd osu-splitter-cli
dotnet build -c Release
```

Add `osu-splitter` to your `~/.local/bin` (make sure `~/.local/bin` is in your `PATH`):

```bash
mkdir -p ~/.local/bin
cat << 'EOF' > ~/.local/bin/osu-splitter
#!/usr/bin/env bash
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
exec dotnet /path/to/osu-splitter-cli/bin/Release/net8.0/osu-splitter.dll "$@"
EOF
chmod +x ~/.local/bin/osu-splitter
```

*(Replace `/path/to/osu-splitter-cli` with your actual cloned path)*

---

## How to Use

While osu!lazer is open with a beatmap selected or playing, run:

```bash
# Split into 3 parts
osu-splitter -3

# Split into 4 parts
osu-splitter -4

# Or simply
osu-splitter 5
```

### Options

```
Usage:
  osu-splitter -<number-of-parts>       e.g. osu-splitter -3
  osu-splitter <number-of-parts>        e.g. osu-splitter 3
  osu-splitter --parts <number>         e.g. osu-splitter --parts 4

Options:
  -n, -p, --parts <N>   Number of parts to split beatmap into (default: 2)
  -new, --new           Create a separate new mapset (default: true)
  --merge               Merge practice diffs into the existing actual mapset
  --suffix <text>       Mapset suffix name when creating new mapset (default: -new)
  --filter <text>       Select beatmap matching text instead of auto-detecting
  --no-import           Package .osz without auto-importing to lazer
  --out <path>          Save output .osz to specific file/directory
  --storage <path>      Override osu!lazer storage directory
  --bin <path>          Override osu!lazer binary directory
  -v, --verbose         Show verbose debug details
  -h, --help            Show this help message
```
