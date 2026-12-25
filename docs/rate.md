# How Rate judges a photo

This describes, step by step, how Rate gets from a photo to its level, and why it does it that way.

Each step says what the program does today, why, and what follows from it. What it's meant to do, but doesn't yet, is set apart like this:

> **Goal:** what's agreed, but not built yet.

- Part 1, below: the measuring without the AI model.
- Still to be written: the levels, the poses, the movements and Best; then the same with [the AI model](model.md).

The history, with all the numbers measured, is in [analysis.md](analysis.md), under "Culling support".

# Part 1. Measuring without the AI model

## Step 1. The RAW is needed

Rate judges the sharpness where the camera focused, not over the whole picture. In a good photo most of the picture may be soft on purpose, and in a bad one the wing may be sharp and the head soft. So Rate has to know where the camera focused, and it reads that from the RAW only. A JPG made by Convert has the RAW's other data, but not this.

The picture is taken from the RAW too: the large JPEG the camera puts into it. The JPG beside the RAW isn't used, for two reasons:

- It may have been sharpened already, in an editing program or when it was resized. That makes its edges steeper than the camera recorded them, so a soft photo could pass as a sharp one.
- It may have been cropped or resized, so the place where the camera focused would be somewhere else in it.

Rate doesn't develop the RAW's own data, so what it measures is the sharpness of the camera's picture, and the camera has sharpened that too. How much depends on the camera's settings. On a Canon it's part of the picture style, which can be changed at any time, also during a shoot. The levels' limits were set on photos taken with the Standard style. With another style the same photo can measure sharper or softer, and get another level.

What follows:

| What's there | What Rate does |
|---|---|
| A JPG and its RAW, with the same name | It's rated. The JPG only shows that the photo is still there; nothing is measured on it. |
| The same, but the RAW has only a small preview in it | It gets no level, as the sharpness of a small picture can't be compared. Small means under 90% of the camera's own picture size. |
| A RAW without its JPG | It isn't rated. Its JPG may have been deleted while culling, and the RAW not yet, or it isn't converted yet. |
| A JPG without its RAW, e.g. a crop, a panorama, a phone's photo or a resized copy | It gets no level, as only the RAW tells where the camera focused. More about it below. |

### A JPG without its RAW

It gets no level, not even with the AI model turned on, and without a level it can't be Best. What happens to it depends on its folder:

- **The folder has RAWs too**, e.g. crops and panoramas among the photos: these JPGs are left out, and Rate says how many.
- **The folder has no RAWs**, e.g. resized copies or a phone's photos: it's rated only if it's the folder you chose. Its photos are only grouped into poses and movements, which are found by comparing the pictures and their shooting times. Only the CSV list gets these: the XMP sidecars are for RAWs only, and FastStone has no place for poses.

> **Goal**, for a folder without RAWs:
>
> - With the AI model, Rate looks for the eye in the whole picture, as there's no focus place to start from. Where it finds one, the JPG can get a level. The poses are needed then too, to choose the Best ones. The levels go to the CSV list and to FastStone's marks on the JPGs.
> - Without the AI model its photos are only grouped into poses and movements, as today. If the CSV list is turned off, Rate skips the folder and says why, as nothing useful would come out of it.
> - To be solved first: these JPGs may have been sharpened or made smaller, and both make the edges steeper. By the usual limits a soft photo could come out as sharp.

## Step 2. What's read from the RAW

In the tables of this part, *kept* means in the measurement file, the hidden `.ratings.json.gz` in the photos' folder. What's in it isn't measured again in the next run. *Shown* means in the details of the run's messages.

| What | Where the camera keeps it | What it's for |
|---|---|---|
| The camera's name | EXIF | It decides whether the focus record can be read, and how. Not kept. |
| The shooting time with its fraction of a second, as exact as the camera records it (the two R5s to the hundredth) | EXIF | The poses and the movements, and finding a renamed photo. Kept. |
| Exposure time, aperture, ISO, focal length | EXIF | Kept and shown, but not used for the level. |
| The AF points: each one's box, which were in focus, which were selected | The AF info, in the maker's own part of the EXIF | Where to measure. Kept: the box around them all, how many there were, and the three sharpest squares with their sharpness. The points themselves aren't needed after the measuring. |
| The AF area mode, e.g. Whole Area AF | The AF info | Kept and shown, but not used. |
| The focus mode, e.g. continuous AF | The camera settings, in the maker's own part | Kept and shown, but not used. |
| What the camera tracked (the eye, the face, the head or the body) and its box | The AF tracking record, near the end of the RAW | Where to measure. Kept and shown. The R5 Mark II records it only with Servo AF, which follows the subject; with One-Shot AF it says nothing. |
| What the camera found: a person, an animal, a vehicle or nothing | The AF tracking record | Kept and shown, but not used. The camera looks for what its setting tells it to, Canon's "Subject to detect", so with Animals set this says mostly an animal. It's recorded only with Servo AF too. The setting itself isn't read. |
| The large JPEG | The RAW's own picture | Everything is measured on it, also the colour averages for the poses. The results are kept, the picture isn't. |

Each camera records its focus in its own way, so Rate needs a reader for each:

| Camera | AF points | Tracking record |
|---|---|---|
| Canon EOS R5 Mark II | yes | yes |
| Canon EOS R5 | yes | no, as far as known |
| Any other | not read yet | not read yet |

What follows:

- A photo of any other camera gets no level. It still belongs to a pose.
- On the R5 the AF point stays in the zone where the subject was first found. If the bird moved on, Rate measures beside it.
- If the focus record is missing or broken, Rate warns, measures the rest, and gives no level.

## Step 3. Where the camera focused

Rate takes the first of these that's there:

1. **The part the camera tracked**, with its box.
2. **The AF points in focus**, if nothing was tracked, as always with One-Shot AF.
3. **The AF area alone**: the points that were selected, if none was in focus.
4. **Nothing**, if none of these is recorded.

The tracked part comes first, as it's the only one that says *what* is there. An AF point only says that something there was in focus.

The place also decides whether the photo gets a level: only if the sharpness there tells something about the subject.

| Where | What it means | Does the photo get a level? |
|---|---|---|
| The eye | The exact spot that matters. | Yes |
| The face or the head | The eye is somewhere in it. | Yes |
| The body | The camera didn't see the head. Sharp feathers don't tell whether the eye is sharp. | No |
| The AF points in focus | Something there was in focus, but not known what: a bird, a branch or a house. | Yes, but it's never Trash by default |
| The AF area alone | The camera may have focused earlier, e.g. with the AF button let go before the shot, so the area doesn't tell where. | No |
| Nothing | The RAW doesn't tell where the camera focused. | No |

A photo without a level is still measured where it can be, and still belongs to a pose.

Where it's a yes, the sharpness measured there (step 4) is compared with the limits in the settings, and that gives Trash, Soft or Sharp. There are three sets of limits, as the same number doesn't mean the same everywhere. A face or a head usually measures sharper than its own eye, and at the AF points in focus it isn't known what was measured. The defaults:

| Where | Trash | Soft | Sharp |
|---|---|---|---|
| The eye | below 230 | 230 to 299 | from 300 |
| The face or the head | below 240 | 240 to 329 | from 330 |
| The AF points in focus | never | below 300 | from 300 |

The limits of the AF points in focus are only the eye's values taken over, not set on photos of their own. That's why there's none for Trash. Each set has a third limit too, for Best, which comes with the poses.

> **Goal:** default limits for the AF points in focus set on photos of their own, judged by eye, with one for Trash too.

How often each happens, on 5,168 photos of birds taken with the R5 Mark II: the eye 59%, the body 19%, the face 17%, the AF area alone 3%, the head 2%. So without the AI model more than a fifth of them get no level, mostly because of the body. On 4,683 other photos with nothing tracked, 58% had AF points in focus and 42% only the AF area.

Rate trusts the camera here and doesn't check it. The camera's known mistakes: the box is beside or behind the eye of a fast bird, a coloured patch of the wing is taken for a face, and a flower for an eye. With One-Shot AF the place is where the focus was set: if you compose the picture again after focusing, or the person moves, Rate measures beside the eye.

## Step 4. How the sharpness is measured there

### What sharpness means here

Rate measures how steep the edges are. At a sharp edge the brightness changes from dark to bright within a pixel or two, at a soft one over many. In a square of 128 × 128 pixels:

1. The picture is turned into brightness only.
2. The edges are found: the places where the brightness changes the most. An edge counts only if the brightness rises by at least 24 of 255 within 5 pixels around it, as weaker ones are mostly noise. Where the brightness doesn't change at all there's no edge, even right beside one.
3. The steepness of an edge is its largest change from one pixel to the next, compared with its whole rise. So the contrast doesn't matter: a faint edge can be as steep as a strong one.
4. The noise can make a single pixel of an edge steeper than the rest. So the steepness is also taken at two more pixels along the edge on each side, and the middle one of the five counts.
5. The edges are sorted into four directions: across, down and the two diagonals. The sharpness of a direction is the value that only the steepest tenth of its edges go beyond, as one lucky edge isn't enough.
6. The average of the four directions is the photo's sharpness. If the bird or the camera moved, the edges along the movement stay sharp and only the others get soft. In the average the soft ones count too, so a photo with motion blur doesn't come out as sharp.
7. A direction with fewer than 6 edges is left out. If none has 6, all the edges are taken together. With fewer than 12 edges in all there's no value, so no level either.

The simpler way would be to measure the fine detail, how much each pixel differs from its neighbours. But contrast misleads that: a soft white head before a dark background comes out sharper than a sharp one in even light.

It's measured on the photo's own pixels, so it's what you see at 100%. Only a picture of more than 5,464 rows is made smaller first, so a camera with more pixels doesn't look softer.

### What the number means

Rate shows the sharpness in thousandths. For a plain edge, 1,000 divided by the number is about how many pixels it takes from dark to bright. Measured on drawn pictures:

| Drawn picture | Sharpness |
|---|---|
| A straight edge that takes 6 pixels or more from dark to bright | about 170 |
| 5 pixels | 200 |
| 4 pixels | 250 |
| 3 pixels | 333 |
| 2 pixels | 500 |
| A black square on white, cut to the pixel | 500 |
| A white line, 1 pixel wide | 500 |
| An edge at 45°, cut to the pixel | 697 |
| A chessboard with squares of 2 × 2 pixels | 707, the most there can be |
| A chessboard with squares of 1 pixel | none, as the brightness is the same on both sides of every pixel |
| A star with edges in every direction, each taking about 3 pixels | 347 |
| The same star, moved 7 pixels sideways during the shot | 266 |

- **A perfect straight edge gives 500, not 1,000.** The change at a pixel is the average of the steps on its two sides. At such an edge one of them is the whole rise, and the other is nothing.
- **An edge at an angle gives more**, as the brightness changes both across and down there.
- **Very soft edges aren't told apart**, as only 5 pixels are looked at on each side. They're all Trash.

No photo gets near 500, as the lens and the sensor spread every edge over a few pixels. In 115 photos with a tracked eye the highest was 369, and half of them were below 297.

What the default limits of the eye mean in pixels: Trash below 230 is an edge that takes more than 4 pixels, Sharp from 300 one that takes about 3, and Best, from 340 by default, one that takes a little less than 3.

### Where the square goes

| Where the camera focused | The squares | Why |
|---|---|---|
| The eye | One, at the middle of its box. | The eye's rim is there, and this is what its limits were set on. |
| The face or the head | One moved across the box, 32 pixels at a time. The sharpest place counts. | Where the eye is in it isn't known. |
| The body | The same. | Kept and shown, but gives no level. |
| The AF points in focus | One at every point, or several side by side in a large zone. The middle one of the three sharpest counts, see below. | Not every point is on something sharp. |
| The AF area alone | One, at its middle. | Kept and shown, but gives no level. |

A box smaller than the square gets one square, at its middle.

There can be many AF points in focus, over 400 in a landscape, so there's a rule for making one value of them:

1. Every point is measured in a square of its own. A large zone is split into as many squares as fit in it, e.g. one of 568 × 568 pixels into 4 × 4.
2. Squares with fewer than 12 edges are left out, e.g. those on the sky.
3. Of the rest the three sharpest are taken, and the middle one of these is the photo's sharpness. If there are only two, it's their average, if only one, that one. If there's none, the photo gets no level.

The average of all the points would be too low, as some are on leaves moved by the wind, or at the near or far end of what's in focus. The sharpest one alone could be a single lucky spot.

How well it works, compared with photos judged by eye at 200%:

- **At a tracked eye** 67% got the same level (115 photos). The limits were set on these photos, so on others it's a little less, about 62%.
- **At a face or a head** 65% (48 photos), on others about 52%. The sharpest place of a whole box isn't always the eye, so it tells less. That place is sharper than the one square at the eye, and that's why the limits are higher.
- **At a body** none of 47 photos would have got the right level by the eye's limits. Its feathers are steeper than the eye, so soft photos came out as sharp. That's why a tracked body gets no level.
- **With motion blur:** 60 sharp eyes were blurred by 7 pixels sideways, as if the bird had moved. Only 2 of them still came out as sharp.

Judged by eye again, the same photo got the same level in 72%, so more than that can't be expected.

### What else is measured there

In a square of 192 × 192 pixels around the same place:

| What | What it's for |
|---|---|
| The brightness of the brightest tenth, and the share burnt out | Choosing the Best of a pose in its usual light. Kept. |
| The middle brightness | Kept and shown, but not used. |
| The share that's dark | Kept, but not used, as a sharp eye can be all black. |
| The fine detail: how much each pixel differs from its neighbours | Kept, but not used. |

> **Goal:**
>
> - The steepness and the fine detail together choose between the photos of a pose. Today the steepness alone does. The fine detail is measured already, so nothing has to be measured again.
> - The fine detail, the ISO and the light value count in the level too. The light value tells how much light there was, worked out from the exposure time, the aperture and the ISO. In low light the noise and the camera's noise reduction smear the fine detail. In a trial of 112 photos this gave the same level as judged by eye in 61%, the steepness alone in 54%. To be confirmed on more photos first.
> - Where the AI model tells the animal's size, the level comes from the steepness, the size, the fine detail and the ISO together. In the trials that got the same level as judged by eye in 63%, the steepness alone in 54%. How its limits will look in the settings is still open.

## Ideas for part 1

These aren't decided yet.

1. **More cameras.** Each needs its own reader. Without one, its photos get no level.
2. **Fast birds.** The R5 Mark II also keeps its 12 earlier tracking records, with their times. They could tell where the bird was going, so where its eye was at the moment of the shot.
3. **What the camera found** isn't used. An eye tracked while no animal or person was found, for example, could be a reason for doubt.
4. **The camera's sharpening.** Canon's RAWs record its values one by one (strength, fineness and threshold), beside the picture style. Rate could read them, and warn when a photo was sharpened in another way than the ones the limits were set on, or than the rest of its folder. It should compare the values, not the style's name, as any style can be changed, and photographers can make their own.
5. **The camera's own JPGs.** For someone who shoots only JPGs, the camera's own JPG may still have the AF points in it, unlike a converted one. Rate doesn't look for them.
6. **Landscapes.** Rate could tell a shallow depth of field from a deep one, and choose the Best of several shots of the same view by that. The pose tells which shots show the same view. To be checked first:
   - Whether the AF points in focus are enough for it. If the camera marks a point only where the picture is sharp enough, there should be fewer of them with a shallower depth of field. Then the place and the sharpness of each point would have to be kept. But the camera may mark only what's at about the distance it focused at, whatever the depth of field is.
   - If they aren't enough, whether squares all over the picture tell it, with the place and the sharpness of each kept. These would need no AF points, so they'd work for every camera.
