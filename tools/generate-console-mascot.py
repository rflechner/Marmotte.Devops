"""Encode the console mascot as a compact RGBA resource. Requires Pillow."""

import struct
from pathlib import Path

from PIL import Image


root = Path(__file__).resolve().parents[1]
source = root / "docs/images/marmotte-console.png"
destination = root / "src/Marmotte.Devops/Assets/marmotte-console.rgba"

with Image.open(source) as image:
    pixels = image.convert("RGBA").resize((64, 64), Image.Resampling.LANCZOS)
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_bytes(struct.pack("<ii", pixels.width, pixels.height) + pixels.tobytes())

print(f"Wrote {destination} ({destination.stat().st_size} bytes)")
