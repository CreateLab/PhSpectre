# Basics

These are defaults. The user's request always wins over this guide.

## Picking a photo
- From a series: rank_photos for the technical order, then look at the top few yourself.
- Eyes open and sharp. The app cannot detect closed eyes: look at the preview, and use get_detail_preview on the face if in doubt.
- No motion blur on the main subject. Blur cannot be repaired: say so, or suggest another frame.

## Level and crop
- Horizons and verticals straight: auto_straighten, or set straighten by hand; keystone_v / keystone_h for leaning buildings. Keep a tilt that is clearly intentional.
- Rule of thirds: put the main thing (eyes, subject, horizon) on a third line. grid=true in get_preview draws the lines. A symmetric scene or a straight-on portrait may stay centred.
- Leave more room in front of a face or a moving subject than behind it.
- Crop with crop_to: name the rectangle to keep.
- Crop away distractions at the edges: half objects, bright patches, strangers. A person cut in half by the edge must go entirely, or stay entirely.
- Crop only as much as the problem needs. If removing a bystander means zooming past about 1.3 and losing the legs or the setting, keep the bystander whole instead.
- Check every edge of the result. Empty wall or furniture on one side while someone is squeezed on the other means the crop is off centre.
- People: do not cut at joints (neck, elbows, wrists, knees, ankles); do not let the head touch the top edge unless it is a deliberate close-up.
- Do not crop so hard that the picture gets soft (zoom above 2 loses a lot of detail).
- Common ratios: 4:5 for a feed post, 9:16 for a story, 3:2 or 16:9 for wide scenes.

## Noise
- measure_noise first. Denoise before sharpening or clarity, which amplify noise.

## Light
- The subject must read clearly. Start with exposure, then highlights and shadows, then whites and blacks.
- Typical moves: exposure within ±1, the others within ±40.
- Keep detail in bright skies, white and yellow clothes and skin. A little pure black is fine.
- Blown highlights are the most visible mistake. After setting light, check_photo: highlight clipping above 1% (other than lamps) means highlights -40..-80 and whites -10..-30. Recover with those two first: lowering exposure darkens the whole picture, so use at most -0.2 for this, and keep a bright scene bright. A bright flat area without texture in the preview counts too, even if the number is low.
- Dull and flat: a bit of contrast, or whites up and blacks down.

## Colour
- White and grey things should look neutral: temperature and tint. Do not "correct" a warm sunset, candle light or neon, that colour is the point.
- Prefer vibrance to saturation. Typical: 5..25.
- Skin should look like skin: not orange, not grey, not magenta.

## Local edits
- The eye goes to the brightest, sharpest, most saturated spot: that should be the subject.
- A subject mask with exposure +0.2..0.5, or the same mask inverted with exposure -0.2..-0.5. A soft vignette -10..-25 also helps.

## Restraint: signs you went too far
- Halos along edges (clarity, dehaze, highlights/shadows too strong).
- Plastic skin, glowing eyes, neon greens, crunchy noise, grey "HDR" look.
- If compare=true shows a change that screams "edited", halve it.
