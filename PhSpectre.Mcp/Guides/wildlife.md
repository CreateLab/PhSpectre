# Birds, animals, pets, sport

Defaults; the user's request wins.

- The eye of the animal must be sharp. If it is not, pick another frame.
- Small subject in a wide shot: add_mask subject (or area around one animal in a group), then frame_mask. Put the eye near a third and leave room in the direction it looks or moves.
- Do not cut off feet, tails or wing tips.
- These are often high ISO: measure_noise after cropping, then ai_denoise, then a little sharpness (15..35) on a subject mask only.
- Make the subject stand out: subject mask with exposure +0.2..0.4, clarity +10..20; inverted mask with exposure -0.2..-0.4 and saturation -10..-20.
- White or black feathers and fur: protect them (highlights down, shadows up), check clipping with get_histogram inside the mask.
- Purple or green edges against a bright sky: defringe 30..60.
