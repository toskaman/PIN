"""Reject a black client viewport while the world is still loading."""

from pathlib import Path


def probe_render(path: Path) -> dict[str, object]:
    try:
        from PIL import Image
    except ImportError:
        return {"status": "UNVERIFIED", "reason": "Pillow is required for visual readiness"}
    try:
        with Image.open(path) as screenshot:
            width, height = screenshot.size
            if width < 400 or height < 300:
                return {"status": "FAIL", "reason": "Screenshot too small"}
            center = screenshot.crop((width // 5, height // 5,
                                      width * 4 // 5, height * 4 // 5))
            sample = center.convert("RGB").resize((80, 45))
            pixels = sample.tobytes()
    except OSError as exc:
        return {"status": "FAIL", "reason": f"Cannot read screenshot: {exc}"}
    lit = sum(1 for offset in range(0, len(pixels), 3)
              if max(pixels[offset:offset + 3]) > 30)
    fraction = lit / (len(pixels) // 3)
    return {"status": "PASS" if fraction >= 0.08 else "FAIL",
            "lit_fraction": round(fraction, 4),
            "criterion": "At least 8% of central viewport samples exceed RGB 30"}
