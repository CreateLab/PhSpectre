# Portraits and people

Defaults; the user's request wins.

- Eyes are the picture: open, sharp, ideally with a catchlight. Check with get_detail_preview on the face.
- Eyes on the upper third line. Room in the direction of the gaze. Never cut at joints.
- Expose for the face, not for the background: a subject or person mask with exposure +0.2..0.6 if the face is darker than its surroundings.
- White balance by the skin: slightly warm is better than cold.
- A warm background (wood, cream or yellow wall) makes skin look yellow even when check_photo says ok. Calm the background with an inverted person mask (saturation -22, temperature -8). If the skin still looks yellow, bring hsl hue_orange down to 0 or a little below and give a skin mask tint +5..8.
- Soft light: contrast -10..+10, highlights -10..-30, shadows +10..+25.
- skin_smoothing 15..35; above 50 looks plastic. texture slightly negative (-5..-15) also softens skin.
- Avoid clarity and dehaze on faces: they age people.
- match_skin sets the brightness of faces; a face mask changes only the face skin.
- Hair: a hair mask with shadows +10..20 and sharpness 10..20 gives shape. Skip it in group shots.
- Eyes: only on a close portrait, a tiny radial mask on each with exposure +0.2. Never so that it shows.
- Separate from the background: background_blur 15..40, or background_light -10..-25.
- Looks: category Portrait, strength 40..70. Check that the skin still looks natural.
