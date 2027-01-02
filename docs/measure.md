# How Measure judges a photo

This describes, step by step, how Measure gets from a photo to its level, and why it does it that way.

Each step says what the program does today, why, and what follows from it. What it's meant to do, but doesn't yet, is set apart like this:

> **Goal:** what's agreed, but not built yet.

- [Part 1](#part-1-measuring-without-the-ai-model): the measuring without the AI model.
- [Part 2](#part-2-measuring-with-the-ai-model): the measuring with it.
- Still to be written: the levels, the poses, the movements and Best.

The history, with all the numbers measured, is in [analysis.md](analysis.md), under "Culling support".

# Part 1. Measuring without the AI model

## Step 1. The RAW is needed

Measure judges the sharpness where the camera focused, not over the whole picture. In a good photo most of the picture may be soft on purpose, and in a bad one the wing may be sharp and the head soft. So Measure has to know where the camera focused, and it reads that from the RAW only. A JPG made by Convert has the RAW's other data, but not this.

The picture is taken from the RAW too: the large JPEG the camera puts into it. The JPG beside the RAW isn't used, for two reasons:

- It may have been sharpened already, in an editing program or when it was resized. That makes its edges steeper than the camera recorded them, so a soft photo could pass as a sharp one.
- It may have been cropped or resized, so the place where the camera focused would be somewhere else in it.

Measure doesn't develop the RAW's own data, so what it measures is the sharpness of the camera's picture, and the camera has sharpened that too. How much depends on the camera's settings. On a Canon it's part of the picture style, which can be changed at any time, also during a shoot. The levels' limits were set on photos taken with the Standard style. With another style the same photo can measure sharper or softer, and get another level.

What follows:

| What's there | What Measure does |
|---|---|
| A JPG and its RAW, with the same name | It's measured. The JPG only shows that the photo is still there; what's measured is the RAW. |
| The same, but the RAW has only a small preview in it | It gets no level, as the sharpness of a small picture can't be compared. Small means under 90% of the camera's own picture size. |
| A RAW whose own JPG was deleted, but a modified one of it is there, e.g. a crop | It's measured the same way, as you've kept the photo. More about it below. |
| A RAW without any JPG | It isn't measured. Its JPG may have been deleted while culling, and the RAW not yet, or it isn't converted yet. |
| A JPG without a RAW, e.g. a phone's photo, a panorama or a resized copy | It gets no level, as only the RAW tells where the camera focused. More about it below. |

### The modified JPGs of a RAW

A JPG belongs to a RAW if it has the same name, or if its name goes on after the RAW's with anything but a digit. So `IMG_0001c.jpg` and `IMG_0001 crop.jpg` belong to `IMG_0001.CR3`, but `IMG_00012.jpg` is another photo. That's the same rule as in Cleanup: a RAW that Cleanup keeps is a photo you've kept, so Measure has to know it too. Without it, Measure could choose another shot of the pose as the Best, though you've kept and edited a better one.

FastStone's mark for the photo's level goes on every JPG of the RAW, also on the modified ones, if marks on the JPGs are turned on. A mark you've set by hand on one of them counts for that file alone, and it's kept unless you turn on "Replace marks already set". There are two exceptions:

- **A modified JPG is never marked as Trash.** You've put work into it, so you wanted to keep it. And if you deleted it by its mark, Cleanup would delete its RAW too.
- **A panorama gets no mark.** A single photo's sharpness says nothing about the whole. Measure knows a panorama by its name, if that has the numbers of its first and last photo, e.g. `IMG_0010-0015p.jpg`.

### A JPG without its RAW

It gets no level, not even with the AI model turned on, and without a level it can't be Best. What happens to it depends on its folder:

- **The folder has RAWs too**, e.g. a phone's photos among the camera's: these JPGs are left out, and Measure says how many.
- **The folder has no RAWs**, e.g. resized copies or a phone's photos: it's looked at only if it's the folder you chose. Its photos are only grouped into poses and movements, which are found by comparing the pictures and their shooting times. Only the Excel list gets these: the XMP sidecars are for RAWs only, and FastStone has no place for poses.

> **Goal**, for a folder without RAWs:
>
> - With the AI model, Measure looks for the eye in the whole picture, as there's no focus place to start from. Where it finds one, the JPG can get a level. The poses are needed then too, to choose the Best ones. The levels go to the Excel list and to FastStone's marks on the JPGs.
> - Without the AI model its photos are only grouped into poses and movements, as today. If the Excel list is turned off, Measure skips the folder and says why, as nothing useful would come out of it.
> - To be solved first: these JPGs may have been sharpened or made smaller, and both make the edges steeper. By the usual limits a soft photo could come out as sharp.

## Step 2. What's read from the RAW

In the tables of this part, *kept* means in the measurement file, the hidden `.measurements.json.gz` in the photos' folder. What's in it isn't measured again in the next run. *Shown* means in the details of the run's messages.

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

Each camera records its focus in its own way, so Measure needs a reader for each:

| Camera | AF points | Tracking record |
|---|---|---|
| Canon EOS R5 Mark II | yes | yes |
| Canon EOS R5 | yes | no, as far as known |
| Any other | not read yet | not read yet |

What follows:

- A photo of any other camera gets no level. It still belongs to a pose.
- On the R5 the AF point stays in the zone where the subject was first found. If the bird moved on, the sharpness is measured beside it.
- If the focus record is missing or broken, Measure warns, measures the rest, and gives no level.

## Step 3. Where the camera focused

Measure takes the first of these that's there:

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

Measure trusts the camera here and doesn't check it. The camera's known mistakes: the box is beside or behind the eye of a fast bird, a coloured patch of the wing is taken for a face, and a flower for an eye. With One-Shot AF the place is where the focus was set: if you compose the picture again after focusing, or the person moves, the sharpness is measured beside the eye.

## Step 4. How the sharpness is measured there

### What sharpness means here

What's measured is how steep the edges are. At a sharp edge the brightness changes from dark to bright within a pixel or two, at a soft one over many. In a square of 128 × 128 pixels:

1. The picture is turned into brightness only.
2. The edge points are found: the pixels where the brightness changes more than at the ones before and behind them, across the edge. So each pixel along an edge is a point, and a long edge has many. A point counts only if the brightness rises by at least 24 of 255 within 5 pixels around it, as weaker ones are mostly noise. Where the brightness doesn't change at all there's no edge, even right beside one.
3. The steepness of a point is the change from one pixel to the next there, compared with the edge's whole rise. So the contrast doesn't matter: a faint edge can be as steep as a strong one.
4. The noise can make a single pixel of an edge steeper than the rest. So the steepness is also taken at two more pixels along the edge on each side, and the middle one of the five counts.
5. The points are sorted by the direction of their edge: across, down and the two diagonals. In each direction the sharpness is taken where its steepest tenth begins: the average of ten points, five just above that limit and five just below it. With fewer than about 50 points it's of fewer, as many above as below. The very steepest ones don't decide, as they can be lucky.
6. The average of the four directions is the photo's sharpness. If the bird or the camera moved, the edges along the movement stay sharp and only the others get soft. In the average the soft ones count too, so a photo with motion blur doesn't come out as sharp.
7. A direction with fewer than 6 points is left out. With fewer than 80 points in all there's no value, so no level either.

So at most 40 points decide. They're kept with the sharpness, each with its place and its steepness, so it can be told where the number comes from.

The simpler way would be to measure the fine detail, how much each pixel differs from its neighbours. But contrast misleads that: a soft white head before a dark background comes out sharper than a sharp one in even light.

It's measured on the photo's own pixels, so it's what you see at 100%. Only a picture of more than 5,464 rows is made smaller first, so a camera with more pixels doesn't look softer.

### What the number means

Measure shows the sharpness in thousandths. For a plain edge, 1,000 divided by the number is about how many pixels it takes from dark to bright. Measured on drawn pictures:

| Drawn picture | Sharpness |
|---|---|
| A straight edge that takes 6 pixels or more from dark to bright | 170 or less |
| 5 pixels | 200 |
| 4 pixels | 250 |
| 3 pixels | 333 |
| 2 pixels | 500 |
| A black square on white, cut to the pixel | 500 |
| A white line, 1 pixel wide | 500 |
| An edge at 45°, cut to the pixel | 697 |
| A chessboard with squares of 2 × 2 pixels | 707, the most there can be |
| A chessboard with squares of 1 pixel | none, as the brightness is the same on both sides of every pixel |
| A round spot, 50 pixels wide, with an edge that takes about 3 pixels | 332 |
| The same spot, moved 7 pixels sideways during the shot | 258 |

- **A perfect straight edge gives 500, not 1,000.** The change at a pixel is the average of the steps on its two sides. At such an edge one of them is the whole rise, and the other is nothing.
- **The angle of an edge doesn't matter** from about 3 pixels on. Only a sharper one gives more when it's slanted, as the diagonal rows of pixels are closer to each other: 0.71 pixels instead of 1.
- **Very soft edges aren't told apart**, as only 5 pixels are looked at on each side. They're all Trash.

No photo gets near 500, as the lens and the sensor spread every edge over a few pixels. On 310 eyes found by the AI model (part 2) the highest was 362, and half of them were below 264.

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
2. Squares with fewer than 80 edge points are left out, e.g. those on the sky.
3. Of the rest the three sharpest are taken, and the middle one of these is the photo's sharpness. If there are only two, it's their average, if only one, that one. If there's none, the photo gets no level.

The average of all the points would be too low, as some are on leaves moved by the wind, or at the near or far end of what's in focus. The sharpest one alone could be a single lucky spot.

How well it works, compared with photos judged by eye at 200%. The first three were measured before every point along an edge counted, which gives numbers about 20 lower at an eye, so they're to be checked again:

- **At a tracked eye** 67% got the same level (115 photos). The limits were set on these photos, so on others it's a little less, about 62%.
- **At a face or a head** 65% (48 photos), on others about 52%. The sharpest place of a whole box isn't always the eye, so it tells less. That place is sharper than the one square at the eye, and that's why the limits are higher.
- **At a body** none of 47 photos would have got the right level by the eye's limits. Its feathers are steeper than the eye, so soft photos came out as sharp. That's why a tracked body gets no level.
- **With motion blur:** 73 eyes were blurred by 7 pixels, once sideways and once up and down, as if the bird had moved. In 144 of the 146 pictures the sharpness fell by 15 or more.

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

## Ideas for part 1

These aren't decided yet.

1. **More cameras.** Each needs its own reader. Without one, its photos get no level.
2. **Fast birds.** The R5 Mark II also keeps its 12 earlier tracking records, with their times. They could tell where the bird was going, so where its eye was at the moment of the shot.
3. **What the camera found** isn't used. An eye tracked while no animal or person was found, for example, could be a reason for doubt.
4. **The camera's sharpening.** Canon's RAWs record its values one by one (strength, fineness and threshold), beside the picture style. Measure could read them, and warn when a photo was sharpened in another way than the ones the limits were set on, or than the rest of its folder. It should compare the values, not the style's name, as any style can be changed, and photographers can make their own.
5. **The camera's own JPGs.** For someone who shoots only JPGs, the camera's own JPG may still have the AF points in it, unlike a converted one. Measure doesn't look for them.
6. **Landscapes.** Measure could tell a shallow depth of field from a deep one, and choose the Best of several shots of the same view by that. The pose tells which shots show the same view. To be checked first:
   - Whether the AF points in focus are enough for it. If the camera marks a point only where the picture is sharp enough, there should be fewer of them with a shallower depth of field. Then the place and the sharpness of each point would have to be kept. But the camera may mark only what's at about the distance it focused at, whatever the depth of field is.
   - If they aren't enough, whether squares all over the picture tell it, with the place and the sharpness of each kept. These would need no AF points, so they'd work for every camera.

# Part 2. Measuring with the AI model

The AI model finds the animal, its head and its eye in the picture. Then the sharpness of that eye's edges is measured, as in step 4. So the model only says *where* to measure. It doesn't say whether the photo is sharp, or good.

Steps 1 to 3 are the same with the model: the RAW is still needed, and the model starts its search at the place where the camera focused.

How to get the model, and what to do when it can't be used, is in [The AI model](model.md).

## What the AI model is

The model has two parts:

- **The ready-made part** is DINOv2, in its small size, made by Meta. It learned from more than a hundred million pictures, without being told what's in them. It cuts a picture into *patches* of 14 × 14 pixels, and describes each by 384 numbers. Patches that show similar things get similar numbers: two of feathers are alike, one of feathers and one of water aren't. What a single number means can't be told.
- **The learned part** was made for Measure: small files that tell how much each of the 384 numbers counts for an animal, for a head and for an eye. Added up, they give each patch three *scores*: how much it looks like a part of an animal, of a head and of an eye. A higher score means that it looks more like one.

The learned part comes mostly from photos of birds:

- **The head and the eye** from 497 photos in which the camera tracked the eye. The box of the tracked eye shows where the eye and the head are, so nobody had to mark them by hand.
- **The animal** from 54 pictures on which its outline was marked by eye.

So the model does best on birds. It knows deer and hares less, and it hasn't been tried on people. It doesn't tell which animal it has found, and it doesn't learn from your photos.

### When the model is used

| What's there | What Measure does |
|---|---|
| The "Use AI model" setting is on, and the model is installed | The model looks for the eye in every photo whose RAW tells where the camera focused. |
| The "Use AI model" setting is off | Every photo is measured and judged as in part 1, even if its eye was found in an earlier run. |
| The "Use AI model" setting is on, but the model isn't installed or can't be used | The photos not measured yet are measured and judged as in part 1. Those already measured with the model in an earlier run are still judged by what it found then (step 8). |
| The RAW has only a small preview in it (step 1) | The model doesn't look at this photo. The photo gets no level, as in part 1. |
| It isn't known where the camera focused, e.g. with a camera whose focus record Measure can't read yet, or for a JPG without its RAW | The model doesn't look at this photo, as its search has nowhere to start. The photo gets no level, as in part 1. |

> **Goal:** where it isn't known where the camera focused, the model looks for the eye in the whole picture. That's for the JPGs in a folder without RAWs (step 1), and for photos from cameras whose focus record Measure can't read yet. Where it finds an eye, the photo can get a level.

The first lines of the run's messages say which version of the model is used and what it runs on, or that it's turned off, not installed, or why it can't be used.

The model looks at each photo at least three times, each time closer: for the animal, for the head and for the eye. Most of the time of a photo goes for these three looks:

| The model runs on | A photo takes |
|---|---|
| The computer's processor | about 4 seconds |
| The computer's separate graphics card, if it has one | about 2 seconds |

These are the times on a notebook with an Intel Core i7-10850H processor and an NVIDIA Quadro T2000 graphics card. The measurements are the same on both: 16 photos were measured both ways, and every value was the same. When the graphics card is used, and when it isn't, is in [The AI model](model.md#the-graphics-card).

Some photos take longer: if the head isn't clear, or the eye isn't sharp and there are other animals in the picture, the model searches the whole picture for other heads (step 10). That's six more looks, and one more for the eye of each head found: about 7 seconds more on the processor or 2.5 on the graphics card, and with eight heads found about 14 or 6.

## Step 5. Finding the animal

The model looks for the animal the camera focused on:

1. The whole picture is made smaller, to 1008 × 672 pixels, or 672 × 1008 in portrait orientation. That's 72 × 48 patches, and each gets a score for being part of an animal. A picture of another ratio than 3:2, e.g. 4:3, is squeezed to this size. That's only for this first look: the next ones are cut from the photo itself.
2. The patches with a score over 0.1 that touch each other, even if only at a corner, are one *piece*. A piece is usually one animal.
3. The place where the camera focused (step 3) chooses the piece: the one with the highest scores there, added up. If there's no piece at that place, the nearest one is taken. If there's no piece in the whole picture, only the patch with the highest score at that place is taken.
4. The model looks at a square around the piece again, scaled to 672 × 672 pixels. The side of the square is 1.35 times the longer side of the piece, but at least 900 pixels of the photo, so a small animal gets some room around it too.
5. In this square the outline of the animal is made finer by the colours: what has the colours of the inside of the animal belongs to it, what has the colours of the background just around it doesn't.
6. If the outline is in several separate parts, only one is kept: the one with the highest scores, added up, inside the piece from point 3. So if a branch crosses the animal, the part behind the branch can be missing, e.g. a bird's tail.

The outline is used for two things: the head is looked for on it (step 6), and the area inside it gives the animal's size: the square root of the area, in pixels of the photo. So an animal that covers as much as a square of 1000 × 1000 pixels is 1000 pixels large. Open wings make it larger, as they're inside the outline. What the size is used for is in step 9.

What follows:

- **With several animals in the picture**, steps 5 to 9 look only at the one the camera focused on. The others are looked for in step 10, but only if its head isn't clear or its eye isn't sharp.
- **Animals that touch or cover each other**, or are very close together, can be one piece. If the closer look at the square then separates them, the part kept (point 6) can be the wrong animal, as the place where the camera focused isn't looked at again there. If it doesn't separate them, the head found can be that of either.

## Step 6. Finding the head

The square around the animal (step 5) has 48 × 48 patches. Each gets a second score, for being part of a head:

1. Of the patches on the animal and those right beside, above or below them, the one with the highest score is the head. A patch is on the animal if more than 15% of it is inside the outline. The middle of the patch chosen is the *head's place*, and its score is the head's score.
2. If that score is under 2.5, the patch with the highest score in the whole square is taken instead, as the outline may have missed the head. So the head can also be found outside the outline, and then it may be the head of another animal.
3. The patches joined to this one, side by side or one above the other, belong to the head too if their score is more than 40% of its score. They give the head's size: the square root of their area, in pixels of the photo. So a head of 9 patches, each covering 20 × 20 pixels of the photo, is 60 pixels large. The size is used in steps 7 and 9.

A head is *clear* if its score is at least 2.5. Only with a clear head is the photo judged at the eye found (steps 7 and 8). This limit of 2.5 isn't a setting. How well it works, on 232 photos of birds, mostly flying:

| | Clear: 2.5 or more | Not clear: under 2.5 |
|---|---|---|
| The head can be seen (221 photos) | 197 | 24 |
| The head is hidden or cut (11 photos) | 0 | 11 |

- In 21 of the 24 the head was found at the right place, but it was small or dark, e.g. on a bird flying straight at the camera. The table is from an earlier learned part. With today's only 9 of these 21 still score under 2.5.
- With a limit of 2.0, 3 of the 11 hidden or cut heads would pass as clear.

**With no clear head, the whole picture is searched for another one** (step 10). If there's none either, the photo's burst decides:

- **If another photo of the burst has a clear head on the animal the camera focused on, the photo is Trash**, whatever was measured at the place where the camera focused. The animal was photographed, and in this photo its head is hidden, cut, turned away or too blurred.
- **If none of them has one there, the photo is judged as in part 1**, at the place where the camera focused. Landscapes, flowers and buildings have no head either, and they aren't Trash for that. A head found only in the whole picture (step 10) doesn't tell that the burst is of an animal: a bird may fly through the photos of a child.

The photos of a burst are at most 2 seconds apart, each from the next, by the time the camera wrote with its fractions of a second, and they have the same size, as another camera's photos may be in the folder too. A photo without this time isn't in any burst. The 2 seconds aren't a setting: of 6,726 photos sorted as landscapes, plants, people, vehicles and buildings none was taken so soon before or after one sorted as an animal.

The score doesn't tell why a head isn't clear, so a head dipped in the water or tucked into the feathers is Trash in such a burst too, see [A photo with no head to see](#a-photo-with-no-head-to-see).

## Step 7. Finding the eye

A patch of step 6 covers about 19 × 19 pixels of the photo with a small bird, and more than 100 × 100 with a large one, so these patches are too rough for the eye. That's why there's a third look:

1. The model looks at the 574 × 574 pixels of the photo around the head's place, in full size.
2. Each patch gets a score for being an eye. The eye has to be on the head, so only the patches near the head's place can be it: at most 1.2 times the head's size away across and down, and never more than 200 pixels. Of those the one with the highest score is the eye.
3. The patches less than 45 pixels from it with a score less than 1.5 lower move the eye's place a little, to their common middle. The higher their score, the more they count.
4. There can be a *second spot*: of the patches within the same distance of the head's place, but at least 70 pixels away from the eye, the one with the highest score. Its score has to be at least 0.5, and at most 1 lower than the eye's. It's measured and kept too, but not used. It can be the other eye, another part of a large eye, or only feathers.

> **Goal:** the third look gets smaller: the 448 × 448 pixels of the photo around the head's place, still in full size. In a trial the eye was found as often as with 574 × 574 pixels, in half the time. What the model learned about eyes has to be learned again for this size.

The 1.2 comes from 428 photos with a clear head and an eye to see. The model found the right eye in 414 of them, and none of these was farther away than 1.1 times the head's size. Of the 14 wrong places 3 were farther than 1.2 times: once the eye of the animal beside it, twice something that isn't an eye. All three heads were small, 100 to 147 pixels, and on all three the eye is now found on the right head.

### When an eye is seen

An eye is *seen* if its score is at least 1. Under that nothing on the head looks much like an eye, as with a closed eye, or a head that's turned away. The photo is still judged at the place that looks the most like one, but in another way (step 8).

This limit isn't a setting, and it's only a first value. Of 178 eyes found right, 4 scored under 1. So did 3 of the 4 places on heads without an eye to see. That's too few to set it well.

The eye is looked for around a head that isn't clear too, but then the photo isn't judged there: what's measured at it is only kept.

### The outline of the eye

The third look also gives the outline of the eye:

1. The patch with the highest score is part of the eye. So are the patches joined to it, side by side or one above the other, that score more than 60% of its score.
2. The edge of these patches is made finer by the colours, as the outline of the animal in step 5. The outline is made of small squares of 4 × 4 pixels.
3. An eye has no dents and no holes. So what the colours left out between its parts belongs to it too, as most of a dark pupil.
4. A very large eye can go on beyond the 574 × 574 pixels. If it reaches their edge, the model looks once more, with the eye in the middle.

The outline gives the size of the eye: the width of a circle that covers as much as the outline. The eyes checked were 21 to 301 pixels wide.

## Step 8. Measuring at the eye found

With a clear head the eye itself is measured, not a square around it:

1. Only the edges in the eye's outline and close around it count, as far as half of its radius. So around an eye 80 pixels wide 20 more pixels count. The edge of the eye is there, and the finest feathers beside it.
2. The sharpness comes from these edges in the same way as in step 4.
3. An edge within 5 pixels of burnt-out light doesn't count, e.g. beside the reflection of the sun in the eye. The light is cut off there at the brightest a picture can show, so its edge looks steep even if it's soft.
4. 20 edge points are enough here, instead of the 80 of step 4. Even a sharp eye of up to about 15 pixels can have fewer than 80.

The square of step 4 has more in it than the eye: feathers, the beak, and what's behind the head. With a small eye most of the square is something else.

In two cases the square of 128 × 128 pixels is measured after all, with its middle at the eye found:

- **No eye is seen** (step 7). Then the outline is that of something else.
- **The eye has fewer than 20 edge points.**

Both are rare: together 2 of 320 photos with a clear head. The two ways can be compared with each other: in 312 photos measured both ways the numbers were less than 20 apart in three of four, and the level was the same in 248, before every point along an edge counted (step 4). The details of the run's messages tell which way a photo was measured, and why.

What follows from the place:

1. **With a clear head, only the eye found counts**, whatever the camera tracked. It replaces all the places of part 1: the tracked eye, the sharpest place in the box of the face or the head, and the AF points in focus.
2. **The "Eye" limits always count there.** Without the model, what the camera tracked decides which of the three sets of limits counts: "Eye", "Tracked face or head" or "AF points in focus".
3. **More photos get a level**: also the ones where the camera tracked only the body, or recorded only the AF area.
4. **Without a clear head**, in the search of step 10 either, the photo is Trash if another photo of its burst has one where the camera focused (step 6). Else it's judged where the camera focused, as in part 1.
5. **If the square is measured, and has fewer than 80 edge points too**, the photo gets no level. Measure doesn't go back to the place where the camera focused then.
6. **The Best of a pose is chosen at the same place**, by the sharpness and the light at the eye found. Which photos are of the same pose is found by the pictures' colours, as without the model, and then by the heads (step 11).
7. **Both places are measured and kept**, the eye found and the place where the camera focused. So after the "Use AI model" setting is turned off, nothing is measured again: the next run judges the photos where the camera focused. After it's turned on, the next run measures the photos again that were measured without the model.

Points 1 to 4 in a table:

| Where the camera focused | Without the model, or without a clear head, in the burst either | With the model and a clear head |
|---|---|---|
| The eye | At the tracked eye, by the "Eye" limits | At the eye found, by the "Eye" limits |
| The face or the head | At the sharpest place of its box, by the "Tracked face or head" limits | At the eye found, by the "Eye" limits |
| The body | No level | At the eye found, by the "Eye" limits |
| The AF points in focus | At these points, by the "AF points in focus" limits, so by default never Trash | At the eye found, by the "Eye" limits, so it can be Trash |
| The AF area alone | No level | At the eye found, by the "Eye" limits |

The "Measured at" column of the Excel list says "the eye the AI model found" for the photos judged there, or "the eye the AI model found on another animal" (step 10), and "no clear head" for the ones that are Trash for that, which have no sharpness there.

If the camera tracked the eye, the two places are usually close to each other: of 119 photos with a tracked eye, the head's place was within 287 pixels of the tracked eye in 94. Of the other 25, 23 were checked by eye: the camera's box was never on the eye, and the place found by the model was on it, or right beside it, in 17.

What the model adds, *kept* and *shown* as in part 1:

| What | What it's for |
|---|---|
| The head's place and score | The eye is looked for around the place, and the score decides whether the photo is judged at the eye found. Kept and shown. |
| The head's size and the animal's size | The head's size tells how far from its middle the eye can be. The two together correct the sharpness if the square is measured, see step 9. Kept and shown. |
| The sharpness on the eye, and its size | The level comes from them, and with the light the Best of a pose. Kept, and shown if the photo is judged there. |
| The points the sharpness comes from (step 4) | To see where the number comes from. Kept for the place that tells the sharpness, not shown yet. |
| The eye's place, and the sharpness and the light in the squares there | The light for the Best of a pose, the sharpness if the eye itself can't be measured. Kept, and shown if used. |
| The eye's score | It tells whether an eye is seen. Kept and shown. |
| The fine detail at the eye | Kept, but not used. |
| The second spot's place and score, and the sharpness, the light and the fine detail there | Kept, but not used. |
| The model's version | It tells whether the photo was measured with the model, and whether with an older one. Kept, and shown if it isn't the installed version. |

### After installing a newer model

Each photo's measurements say which version of the model measured it. Installing a newer model doesn't start measuring the older photos again, as that can take hours:

- **Photos measured with an older model** keep their measurements. The run's messages say how many there are in each folder and which versions measured them, and a warning at the end gives their number in all folders.
- **"Measure again"** on the Measure page, or `-force` on the command line, measures these photos with the installed model, and only these. The others would get the same numbers again. If you stop the run, the next one with "Measure again" goes on with the photos that are left.
- **New photos** are measured with the installed model. So until you use "Measure again", a folder can have photos measured with two versions, and they're compared with each other.
- **Without asking**, a photo is measured again with the installed model if it was measured without the model, if its file has changed, if the program measures in a new way since then, or if you changed the "Sharp from" limit or how much the eye's size counts, and the whole picture has to be searched for that (step 10).
- **Photos measured with a newer model** than the installed one, e.g. on another computer, are taken as they are, and the run warns about them. "Measure again" and a raised limit leave them alone, so an older model doesn't replace what a newer one found.
- **If the model is turned off or can't be used**, "Measure again" measures nothing, and what the model found in earlier runs is kept.

### How well it works

Checked on 320 photos of animals, mostly birds, each judged by eye at 200%: 219 of them, 68%, got the same level. That's about as often as the same eye gets the same level when it's judged by eye twice, so not much more can be expected. How much the size counts (step 9) was chosen on the same photos, which makes this a little too good.

An older comparison, from when Measure still measured the square at the eye found and no size counted. Compared with photos judged by eye at 200%, nearly all of birds. "Right" means that the photo got the same level as when judged by eye:

| What the camera tracked | Right at the camera's place | Right at the eye found |
|---|---|---|
| The eye | 67% of 115 photos | 59% of 118 |
| The face or the head | 65% of 48 | 63% of 49 |
| The body | none of 47, so they get no level | 70% of 46 |

- **The biggest gain is at a tracked body.** Without the model these photos get no level, and they're 19% of the bird photos (step 3).
- **At a tracked eye, face or head the square at the eye found wasn't better than the camera's place.** The limits were set on these photos at the camera's place, which makes the "Right at the camera's place" column a little too good: on other photos it's about 62% for a tracked eye and 52% for a tracked face or head. At the eye found the "Eye" limits were used, though they weren't set there.
- **At a tracked face or head it orders the photos better.** Take two photos, one judged sharper than the other. The sharper one has the higher number in 91% of these pairs at the eye found, and in 79% at the camera's place. At a tracked eye the two are about the same, 88% and 89%.

> **Goal:** the "Eye" limits checked on other animals, people, and other cameras.

The model's known mistakes:

- The model takes something else for the head: the head of another animal beside the one in focus, sharp reeds, or a reflection in the water.
- The model finds the head, but the eye can't be seen, as it's closed, or the head is turned away or too dark. The photo is still judged at the place that looks the most like an eye. If the score there is 1 or more, that place is measured as an eye, though it isn't one.
- The model takes feathers beside the eye for the eye.

## Step 9. Correcting the sharpness by the eye's size

The same blur doesn't look the same on a small and on a large eye. A large eye can be a little soft and still look sharp. On a small, distant eye that's as soft there's nothing left to see.

So the sharpness measured on the eye (step 8) is corrected by the size of the eye in the photo, the size of its outline (step 7) without what's around it:

1. An eye of 85 pixels stays as measured, which is about the middle of the eyes checked.
2. Each time the size doubles, the sharpness gets 25 more. Each time it halves, it gets 25 less. This 25 is a setting, see below.
3. A size under 20 pixels counts as 20, and one over 300 pixels as 300. No smaller or larger eyes were checked, so nothing is known about them. And a wrong outline does less harm this way.

What it gives:

| The size of the eye | The correction | A sharpness of 300 becomes |
|---|---|---|
| 20 pixels or less | −52 | 248 |
| 30 pixels | −38 | 262 |
| 42 pixels | −25 | 275 |
| 60 pixels | −13 | 287 |
| 85 pixels | 0 | 300 |
| 120 pixels | +12 | 312 |
| 170 pixels | +25 | 325 |
| 300 pixels or more | +45 | 345 |

What follows:

- **The corrected sharpness is the one that counts**: it's compared with the "Eye" limits, it's what the photos of a pose are compared by, and it's in the "Sharpness" column of the Excel list. The details of the run's messages show both numbers.
- **It can change the level only within 52 of a limit.** The sharpness itself still counts by far the most.
- **Only the sharpness at an eye found is corrected.** For a photo judged where the camera focused no size counts.
- **In a photo of more than 5,464 rows** the size is made smaller too, as the picture is for the measuring (step 4).

The 25 was chosen on 320 photos judged by eye. With it 219 got the same level as when judged by eye. Without the correction it was 203, with half of it 214, and with twice as much 205.

**The setting "An eye twice as large counts as sharper by"**, among the sharpness limits on the Settings page, changes the 25. It can be from 0 to 50. With a higher number small eyes have to be sharper for the same level, and large ones less sharp. With 0 no size counts. After a change nothing has to be measured again, as the sharpness and the size of the eye are kept apart. Only a photo that falls under the "Sharp from" limit by it is looked at once more, if there are other animals in it (step 10).

### Where the eye itself isn't measured

If the square is measured instead of the eye (step 8), there's no size of the eye to go by. Then the size of the animal corrects the sharpness, more roughly:

1. The size is made of the head's size (step 6) and the whole animal's size (step 5), which count equally: they're multiplied, and the square root is taken. So a head of 350 pixels on an animal of 1,400 pixels gives 700 pixels. The head alone would be wrong for a bird with open wings: its head is small, though the bird fills the picture.
2. At 700 pixels nothing changes. Each time the size doubles, the sharpness gets 15 more. Each time it halves, it gets 15 less. That goes with the setting of the eye's size, 15 with its 25, so 30 with 50 and nothing with 0.
3. A size under 200 pixels counts as 200, and one over 1,400 pixels as 1,400. So the correction is from −27 to +15.

## Step 10. Looking for other heads

Of a flock or a family usually only a few animals are sharp, and the camera may have focused on another one. So the model searches the whole picture for other heads, but only in the photos where that can change the level:

- The head found in step 6 isn't clear.
- Or its corrected sharpness (step 9) is under the "Sharp from" limit of the eye, or there are too few edges for a sharpness (step 8), and there are other animals in the picture. There are if the first look has found another piece of at least 3 patches (step 5), or if there's another clear head in the square around the animal, as where two animals touch each other.

How it searches:

1. It looks at six squares of the picture that overlap, three along its longer side and two along its shorter side, each scaled to 672 × 672 pixels. The side of a square is 40% of the longer side: 3,277 pixels in a photo of 8,192 × 5,464.
2. In each square the patches that score 2.5 or more as a head can be heads, if they're on an animal or touch one, so reeds and branches don't count. The patches at the edge of the square aren't used, as half a head there can look like a whole one. The next square has them farther inside.
3. Each head is taken once, at its highest score. Two places are the same head if they're nearer to each other than the size of the larger head, or than 3% of the longer side of the picture. The clear head of step 6 isn't taken again, so every head found is taken for another animal's.
4. The eight heads with the highest scores are kept. The eye of each is looked for, with its outline (step 7), and the sharpness there is measured (step 8) and corrected (step 9). If the head of step 6 isn't clear, a head found on the same animal is its own, and the animal keeps its size from step 5.

**The sharpest clear head decides**: of the head of step 6, if it's clear, and the heads found here, the one with the highest corrected sharpness. A head found here counts only if its eye scores 1.5 or more. As the sharpest of up to nine heads decides, a mistake, e.g. sharp feathers taken for a head, would easily be that one.

What follows:

- **The photo can get its level from another animal than the one the camera focused on.** The details of the run's messages and the Excel list say so.
- **If the head of step 6 is clear, the search can only raise the level**, never lower it.
- **If it isn't clear, another animal decides even if it's blurred**, and even if the place where the camera focused is sharp. The photo is judged there only if no head found in the whole picture counts, and no other photo of its burst has a clear one where the camera focused (step 6).
- **The sizes of the head and the animal are rougher than in steps 5 and 6**, as a square of the search covers much more of the picture. In 45 photos the same head was measured both ways: from the squares a small head came out up to 1.8 times as large, and a large one up to a third smaller. The eye is looked at in full size here too, so its outline and its size aren't rougher.
- **In a flock of more than eight the sharpest one can be missed**, as the eight are chosen by the score, not by the sharpness.
- **A photo is searched only once**, as what was found is kept. If you raise the "Sharp from" limit, or change how much the eye's size counts (step 9), the next run measures the photos again that fall under the limit now and weren't searched yet.

## Step 11. Comparing the heads

Two photos are of the same pose if their pictures are alike. Measure finds that by their colours, added up across and down the picture, with the model and without it. But if a bird only turns its head or opens its beak, these colours hardly change. So with the model the heads are compared too, and two photos whose heads are different aren't of the same pose.

The heads of two photos are compared if all of these are true:

- The photos can be of the same pose: they were taken within the "Time window" setting of each other (120 seconds by default), and the camera focused on the same spot.
- Their colours are at least 80% alike, or at least as alike as the "Likeness" setting says, if that's less than 80%.
- At least one of the two heads found in step 6 is clear.
- Neither photo belongs to a movement, like a bird flying. There the surroundings change too, and can be as important as the head.

How they're compared:

1. The two photos are laid on each other. Each patch of the animals in the closer square (step 5) is matched with the patch most like it in the other photo. Most of the matches agree on how far the animal moved, and how much larger or smaller it is. The rest is left out.
2. Every patch of the head is compared with the patch at the same place in the other photo, from the first photo to the second and back. The patches of the head are the ones nearer to its middle than 0.9 times its size. The patches of two photos never cover exactly the same part of the head. So the patches next to that place are tried too, and the whole head moved by half a patch in each direction, and the most alike counts.
3. Two numbers come out of it: how alike the patches of the head are **on average**, and how alike its **least alike tenth** is, which is the value that only a tenth of the patches is under.
4. The heads are different if the average is under 87%, or the least alike tenth is under 80%. The second limit is for what changes only a small part of the head, like opening the beak.

What follows:

- **The heads only take a pose apart.** Two photos whose colours aren't alike enough aren't of the same pose, even if the heads are the same.
- **Only the head of step 6 is compared**, the head of the animal the camera focused on. If only its body moved, or only another animal, the colours alone decide.
- **If only one of the two heads is clear**, its place is compared in the other photo too. So if the head is turned away or hidden in one of them, the heads usually come out different.
- **If neither head is clear, or the photos can't be laid on each other**, the colours alone decide.
- **A photo is compared with the sharpest one of the pose**, as with the colours. Two others of the same pose can differ from each other a little more.
- **The same head can look different** if the closer square is much larger in one of the two photos, as the model sees the head at another scale then. In the trials that took one pose apart wrongly, of 38 pairs of photos.
- **The two numbers of every pair compared are kept.** The patches aren't: they stay in the computer's memory until the photos of the folder are done. So if a folder was measured before Measure compared heads, or gets new photos later, the model looks again at the photos that have to be compared. That's done once, and takes two of the three looks. If you change the "Likeness" setting to a value from 80 to 100%, nothing has to be looked at again.
- **If the "Use AI model" setting is off**, the heads don't count, not even the ones compared in an earlier run.

The run's messages say how many pairs of photos aren't of the same pose because of their heads. The details name them, with the two numbers.

> **Goal:** the 87% and the 80% set again on more photos.

## What the model is still meant for

This is agreed, but the program doesn't do it yet. The numbers come from trials on whole folders of bird photos.

### A photo with no head to see

Within a burst that shows a head this is done (step 6). What's left:

> **Goal:** a photo in which the head is hidden, cut or too dark is Trash, even if something else in it is sharp.
>
> - A head cut by the edge of the picture can still be clear to the model. Then it's to count as none.
> - "Too dark" was a middle brightness under 20 of 255 at the eye.
> - A whole burst without a head, or a single photo, is judged where the camera focused, as it can be a flower or a landscape. How Measure tells a hidden head from these is still open.
> - A head in the water, as with a fishing bird, or one tucked into the feathers isn't a fault, but such a photo is Trash now if its burst shows a head. How Measure tells these is open too.

### The best of a pose

Today the Best of a pose is its sharpest photo that has the usual light of the pose.

> **Goal:** how close the animal is counts too: the same pose from closer is the same pose, but the better photo.
>
> - How much larger the animal is in one of two photos comes out when they're laid on each other (step 11).
> - Checked on 2,344 pairs of a kept and a deleted photo of the same pose: the sharpness alone chose the kept one in 76%, the sharpness, the light and how close the animal is together in 79%.

## Ideas for part 2

These aren't decided yet.

1. **The second spot.** Where both eyes can be seen, the sharper one could count. First the feathers taken for an eye have to be told apart.
2. **The reflection in the water** could decide between photos of the same pose: whole and calm is better than broken by the waves.
3. **A smaller first look**, 672 × 448 pixels instead of 1008 × 672, would take a third of the time. But then a patch covers 1.5 times as many pixels of the photo in both directions, so a small animal is only a few patches wide. It has to be tried on more photos with small animals first.
4. **The animal's real size.** The distance the camera focused at and the focal length could tell a small bird from up close from a large one far away. The R5 and the R5 Mark II record the distance, but only in steps of about 15%. The pose changes the size too: an egret is almost twice as tall with its neck stretched. And birds of the same species aren't all the same size. So it could only tell very different sizes apart, e.g. a kingfisher from an egret.
5. **A quicker search for other heads** (step 10): a closer look only at the animals the first look has found already, instead of the six squares. In a trial that took about 1 second instead of 7 on the processor, and it missed no animal in 50 photos. But 21 of those had only one animal. So it has to be tried on more photos with several, also small ones close together.
6. **Several sharp animals in one photo** could rate it higher: the model finds the heads and measures each one's sharpness already (step 10). For two birds it can matter a lot whether both are sharp. With three it's still possible, but with more it's very rare that all are. So there could be a limit: only up to two or three sharp animals count, and in a flock the others aren't missed. What it needs:
   - Today the other heads are looked for only if the first one isn't clear or its eye isn't sharp. So photos with one sharp animal and others beside it would have to be searched too, and they'd take longer.
   - It has to be decided what "higher" is: a higher level, or only being preferred as the Best of a pose.
7. **A setting for comparing the heads** (step 11), so it can be turned off without turning off the model.
8. **The same square for both photos** when their heads are compared (step 11), where the closer square is much larger in one of them. The model would have to look at one of them once more. In a trial that put right the pair that was taken apart wrongly, but only just.
