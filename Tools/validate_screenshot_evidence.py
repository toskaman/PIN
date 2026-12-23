#!/usr/bin/env python3
"""
Screenshot Evidence Quality Validation Tool for Firefall Reconstruction.
Inspects image dimensions, file size, luminance, near-black percentage, entropy,
identical pixels, and classifies screenshots according to audit standards.
"""

import os
import sys
import math
from PIL import Image
import numpy as np

def calculate_entropy(gray_arr):
    # gray_arr is 2D uint8 numpy array
    hist, _ = np.histogram(gray_arr, bins=256, range=(0, 256))
    hist = hist[hist > 0]
    prob = hist / hist.sum()
    return -np.sum(prob * np.log2(prob))

def analyze_image(path):
    info = {
        "file": os.path.basename(path),
        "path": path,
        "exists": False,
        "readable": False,
        "width": 0,
        "height": 0,
        "file_size": 0,
        "mean_lum": 0.0,
        "std_lum": 0.0,
        "black_pct": 0.0,
        "near_black_pct": 0.0,
        "max_identical_pct": 0.0,
        "entropy": 0.0,
        "status": "UNKNOWN",
        "reason": ""
    }

    if not os.path.exists(path):
        info["status"] = "REJECTED_MISSING"
        info["reason"] = "File does not exist"
        return info

    info["exists"] = True
    info["file_size"] = os.path.getsize(path)

    if info["file_size"] == 0:
        info["status"] = "REJECTED_BLANK"
        info["reason"] = "Zero-byte file"
        return info

    try:
        with Image.open(path) as img:
            info["readable"] = True
            w, h = img.size
            info["width"] = w
            info["height"] = h
            
            if w < 320 or h < 240:
                info["status"] = "REJECTED_CORRUPT"
                info["reason"] = f"Abnormally small dimensions ({w}x{h})"
                return info

            # Convert to RGB
            rgb_img = img.convert("RGB")
            arr = np.array(rgb_img, dtype=np.uint8)
            
            # Grayscale for luminance & black checks
            gray = np.dot(arr[..., :3], [0.2989, 0.5870, 0.1140])
            
            total_pixels = w * h
            black_pixels = np.sum(gray < 5)
            near_black_pixels = np.sum(gray < 25)
            
            info["black_pct"] = round(float(black_pixels) / total_pixels * 100.0, 2)
            info["near_black_pct"] = round(float(near_black_pixels) / total_pixels * 100.0, 2)
            info["mean_lum"] = round(float(np.mean(gray)), 2)
            info["std_lum"] = round(float(np.std(gray)), 2)
            
            # Entropy
            info["entropy"] = round(calculate_entropy(gray.astype(np.uint8)), 3)
            
            # Check most frequent color
            flat_rgb = arr.reshape(-1, 3)
            if total_pixels > 500000:
                step = total_pixels // 250000
                flat_sample = flat_rgb[::step]
            else:
                flat_sample = flat_rgb
                
            unique, counts = np.unique(flat_sample, axis=0, return_counts=True)
            max_count = np.max(counts)
            info["max_identical_pct"] = round(float(max_count) / len(flat_sample) * 100.0, 2)

            # Automated classification rules
            if info["near_black_pct"] > 95.0:
                info["status"] = "REJECTED_BLACK"
                info["reason"] = f"Near-black pixels: {info['near_black_pct']}% (>95%)"
            elif info["black_pct"] > 90.0:
                info["status"] = "REJECTED_BLACK"
                info["reason"] = f"Pure black pixels: {info['black_pct']}% (>90%)"
            elif info["max_identical_pct"] > 95.0:
                info["status"] = "REJECTED_BLANK"
                info["reason"] = f"Single color dominates {info['max_identical_pct']}% of pixels"
            elif info["entropy"] < 1.0:
                info["status"] = "REJECTED_CORRUPT"
                info["reason"] = f"Extremely low entropy ({info['entropy']})"
            elif info["std_lum"] < 3.0:
                info["status"] = "REJECTED_BLANK"
                info["reason"] = f"Extremely flat luminance variance ({info['std_lum']})"
            else:
                info["status"] = "PRECHECK_PASSED"
                info["reason"] = "Passes automated pixel variance and luminance prechecks"

    except Exception as e:
        info["status"] = "REJECTED_CORRUPT"
        info["reason"] = f"Failed to read/decode image: {e}"

    return info

def scan_directory(dir_path):
    results = []
    if not os.path.exists(dir_path):
        return results
    for root, _, files in os.walk(dir_path):
        for f in sorted(files):
            if f.lower().endswith(('.png', '.jpg', '.jpeg', '.bmp')):
                p = os.path.join(root, f)
                results.append(analyze_image(p))
    return results

if __name__ == "__main__":
    targets = sys.argv[1:] if len(sys.argv) > 1 else [
        os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "research", "testing", "screenshots"),
        os.path.join(os.path.expanduser("~"), "Pictures", "Firefall")
    ]
    
    print(f"{'FILE':45} | {'DIM':11} | {'SIZE':9} | {'BLACK%':6} | {'NR_BLK%':7} | {'LUM':6} | {'ENTROPY':7} | {'STATUS':18} | REASON")
    print("-" * 135)
    
    for t in targets:
        if os.path.isdir(t):
            res_list = scan_directory(t)
            for r in res_list:
                dim = f"{r['width']}x{r['height']}"
                size = f"{r['file_size']}B"
                print(f"{r['file']:45} | {dim:11} | {size:9} | {r['black_pct']:6.1f} | {r['near_black_pct']:7.1f} | {r['mean_lum']:6.1f} | {r['entropy']:7.3f} | {r['status']:18} | {r['reason']}")
        elif os.path.isfile(t):
            r = analyze_image(t)
            dim = f"{r['width']}x{r['height']}"
            size = f"{r['file_size']}B"
            print(f"{r['file']:45} | {dim:11} | {size:9} | {r['black_pct']:6.1f} | {r['near_black_pct']:7.1f} | {r['mean_lum']:6.1f} | {r['entropy']:7.3f} | {r['status']:18} | {r['reason']}")
