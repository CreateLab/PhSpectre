# Subject model

`Models/u2netp.onnx` is **U²-Net-p** (Apache-2.0), used by the "Main subject" and "Subject in area" masks. It runs on
the device; no picture leaves it.

- Authors and licence: <https://github.com/xuebinqin/U-2-Net> (trained on DUTS-TR).
- ONNX export: <https://github.com/danielgatis/rembg/releases/download/v0.0.0/u2netp.onnx>, 4,574,861 bytes,
  SHA-256 `309c8469258dda742793dce0ebea8e6dd393174f89934733ecc8b14c76f4ddd8`, used unchanged.
- Input: `1 x 3 x 320 x 320`, RGB divided by the brightest value, then ImageNet mean and deviation. First output:
  `1 x 1 x 320 x 320`, already 0..1; stretched to the full range, or treated as "no subject" when its highest value
  is under 0.5.

## Why this model

Compared on 62 photos (people, pets, objects, buildings, scenes without a subject), desktop CPU:

| Model | Size | Median time with edge refinement | Notes |
|---|---|---|---|
| U²-Net-p | 4.6 MB | 189 ms | close to the larger ones on people, pets and objects |
| Silueta | 44 MB (about 22 MB as float16) | 481 ms | over the size limit, origin of the weights unclear, misses more subjects |
| IS-Net general use | 179 MB (about 89 MB as float16) | 948 ms | finest detail, far over the size limit |

Weak spots of U²-Net-p: strongly shaded night portraits, thin branches, subjects partly hidden behind other things.
