// The results about the sharpness: a histogram for each word, with limits and factors to try
(() => {
    const place = document.getElementById('Histograms');
    if (!place) return;
    const words = JSON.parse(document.getElementById('Words').textContent);
    const soft = Number(document.getElementById('Words').dataset.soft);
    const eyes = JSON.parse(document.getElementById('EyesJudged').textContent).map(eye => ({ ...eye, word: words.findIndex(word => word.word === eye.word) }));
    const sliders = [...document.querySelectorAll('#Settings input[type="range"]')];
    const limits = sliders.filter(slider => slider.dataset.type === 'limit');
    const factors = sliders.filter(slider => slider.dataset.type === 'factor');
    const eyeSettings = sliders.filter(slider => slider.dataset.type === 'eye');
    const onlyTheEye = document.getElementById('OnlyTheEye');
    const measuredAt = document.getElementById('MeasuredAt');
    const barWidth = document.getElementById('BarWidth');
    const eyeSize = document.getElementById('EyeSize');
    const onlyMarked = document.getElementById('OnlyMarked');
    const sameLevel = document.getElementById('SameLevel');
    const reset = document.getElementById('Reset');
    const tried = [...limits, ...factors, ...eyeSettings];
    const chosenTitle = document.getElementById('ChosenTitle');
    const chosenEyes = document.getElementById('ChosenEyes');
    const [from, to] = [100, 450];
    const [left, right, top, rowHeight, barHeight] = [158, 12, 26, 96, 72];

    // By the ids of the sliders and of the box
    const original = { ...Object.fromEntries(tried.map(slider => [slider.id, Number(slider.dataset.original)])), OnlyTheEye: false };
    const keptAs = 'SharpnessResults';
    let changed = { ...original, ...JSON.parse(sessionStorage.getItem(keptAs) ?? '{}') };
    let isOriginalShown = false;
    const measuring = document.getElementById('MeasuringTheEyes');
    let isMeasuring = !!measuring;
    let chosen = null;
    let shownLevels = [];

    // The size of the eye is compared only on the ones that have it
    const marked = eyes.filter(eye => eye.factors.EyeSize);
    onlyMarked.checked = marked.length > 0 && changed.EyeSize > 0;
    onlyMarked.labels[0].textContent = `Only the ${marked.length} eye${marked.length === 1 ? '' : 's'} with the size marked`;
    document.getElementById('OnlyMarkedPlace').classList.toggle('d-none', marked.length === 0 || marked.length === eyes.length);

    // Of the eye alone if that's asked for and it has enough edges, of the large square if it's a small one, else none
    function measuredOf(eye, values) {
        if (!values.OnlyTheEye) return { sharpness: eye.sharpness };
        if (!eye.onTheEye) return null;
        const { sharpness, edges } = eye.onTheEye;
        if (sharpness !== null && edges >= values.LeastEdges) return { sharpness, edges };
        return eye.factors.EyeSize.value < values.HeadBelow ? { sharpness: eye.sharpness, edges, isOfTheHead: true } : null;
    }

    // The same ones for the numbers in brackets
    const counted = () => (onlyMarked.checked ? marked : eyes).filter(eye => measuredOf(eye, changed));

    // As Rate counts, in whole thousandths
    const sharpnessOf = (eye, values) => Math.floor(measuredOf(eye, values).sharpness + factors.reduce((sum, { id }) => {
        const factor = eye.factors[id];
        return sum + (factor ? Math.round(values[id] * factor.counts) : 0);
    }, 0));
    const isAtMostSoft = (eye, values) => values.OnlyTheEye && eye.onTheEye.edges < values.MoreThanSoftFrom;
    const levelOf = (eye, values) => {
        const sharpness = sharpnessOf(eye, values);
        const level = limits.filter(({ id }) => sharpness >= values[id]).length;
        return isAtMostSoft(eye, values) ? Math.min(level, soft) : level;
    };
    const inPercent = share => Number.isFinite(share) ? `${Math.round(100 * share)}%` : '–';

    // As at the sliders, with the original in brackets
    const inBoth = (share, originalShare) => `<b>${inPercent(share)}</b> (${inPercent(originalShare)})`;

    function outcomeOf(values) {
        const eyesOf = words.map((_, word) => counted().filter(eye => eye.word === word));
        const ofWords = eyesOf.map(ofWord => ofWord.map(eye => sharpnessOf(eye, values)));
        const same = eyesOf.map((ofWord, word) => ofWord.filter(eye => levelOf(eye, values) === word).length / ofWord.length);
        const judged = same.filter(Number.isFinite);
        const apart = ofWords.slice(1).map((upper, lower) => {
            let inOrder = 0;
            for (const one of ofWords[lower]) for (const other of upper) inOrder += other > one ? 1 : other === one ? 0.5 : 0;
            return inOrder / (ofWords[lower].length * upper.length);
        });
        return { same, apart, average: judged.reduce((sum, share) => sum + share, 0) / judged.length };
    }

    function drawn(name, attributes, parent, text) {
        const element = document.createElementNS('http://www.w3.org/2000/svg', name);
        for (const [attribute, value] of Object.entries(attributes)) element.setAttribute(attribute, value);
        if (text !== undefined) element.textContent = text;
        parent.append(element);
        return element;
    }

    const height = top + words.length * rowHeight;
    const picture = drawn('svg', { height: height + 22, role: 'group', 'aria-label': 'Histograms of the sharpness, one for each word' }, place);
    const scale = drawn('g', {}, picture);
    const bars = drawn('g', {}, picture);
    let width = 0;
    const placeOf = sharpness => left + (sharpness - from) / (to - from) * (width - left - right);

    const lines = limits.map((slider, n) => {
        const line = drawn('g', { class: 'limit' }, picture);
        drawn('title', {}, line, slider.labels[0].firstElementChild.textContent);
        drawn('line', { x1: 0, x2: 0, y1: 20, y2: height }, line);
        // Wide enough to take hold of
        drawn('rect', { x: -5, y: 20, width: 10, height: height - 20, style: 'fill: transparent' }, line);
        drawn('rect', { x: -19, y: 0, width: 38, height: 20, rx: 4 }, line);
        drawn('text', { x: 0, y: 14.5, 'text-anchor': 'middle' }, line);
        line.addEventListener('pointerdown', event => {
            event.preventDefault();
            line.setPointerCapture(event.pointerId);
        });
        line.addEventListener('pointermove', event => {
            if (!line.hasPointerCapture(event.pointerId)) return;
            const x = event.clientX - picture.getBoundingClientRect().left;
            move(slider, Math.round(from + (x - left) / (width - left - right) * (to - from)));
        });
        return line;
    });

    // The other limits give way, so they stay in their order
    function move(slider, value) {
        const values = { ...changed };
        values[slider.id] = Math.min(slider.max, Math.max(slider.min, value));
        const n = limits.indexOf(slider);
        if (n >= 0) {
            limits.slice(0, n).forEach(({ id }) => values[id] = Math.min(values[id], values[slider.id]));
            limits.slice(n + 1).forEach(({ id }) => values[id] = Math.max(values[id], values[slider.id]));
        } else choose(null);
        if (slider === eyeSize && changed.EyeSize === 0 && value > 0 && marked.length > 0) onlyMarked.checked = true;
        setChanged(values);
    }

    // The words can only be compared on the ones measured
    function tellMeasured(values) {
        document.getElementById('OnTheEye').classList.toggle('d-none', !values.OnlyTheEye);
        const isUsed = changed.OnlyTheEye;
        onlyTheEye.checked = values.OnlyTheEye;
        onlyTheEye.disabled = isOriginalShown || isMeasuring || marked.length === 0;
        onlyMarked.disabled = isUsed;
        if (isUsed) onlyMarked.checked = true;
        const measured = marked.map(eye => measuredOf(eye, values));
        const ofTheHead = measured.filter(at => at?.isOfTheHead).length;
        const none = measured.filter(at => !at).length;
        const atMostSoft = values.OnlyTheEye ? marked.filter((eye, n) => measured[n] && isAtMostSoft(eye, values)).length : 0;
        measuredAt.textContent = `Eye: ${measured.length - ofTheHead - none}, head: ${ofTheHead}, not counted: ${none}\nAt most ${words[soft].name}: ${atMostSoft}`;
    }

    function setChanged(values) {
        changed = values;
        sessionStorage.setItem(keptAs, JSON.stringify(changed));
        show();
    }

    function show() {
        const values = isOriginalShown ? original : changed;
        const step = Number(barWidth.value);
        for (const slider of tried) {
            slider.value = values[slider.id];
            slider.disabled = isOriginalShown;
        }
        tellMeasured(values);
        reset.disabled = isOriginalShown || Object.keys(original).every(id => changed[id] === original[id]);
        picture.classList.toggle('is-original-shown', isOriginalShown);
        for (const slider of sliders) slider.labels[0].querySelector('output').textContent = values[slider.id] ?? slider.value;
        for (const button of document.querySelectorAll('#Shown button')) {
            const isShown = (button.dataset.shown === 'original') === isOriginalShown;
            button.classList.toggle('active', isShown);
            button.setAttribute('aria-pressed', isShown);
        }
        const outcome = outcomeOf(values);
        const originalOutcome = outcomeOf(original);
        sameLevel.innerHTML = inBoth(outcome.average, originalOutcome.average);
        draw(values, step, outcome, originalOutcome);
        tellLevels(values);
    }

    function drawnShare(x, y, name, share, originalShare) {
        const text = drawn('text', { x, y, fill: '#6c757d' }, scale, `${name}: `);
        drawn('tspan', { 'font-weight': 600, fill: '#212529' }, text, inPercent(share));
        drawn('tspan', {}, text, ` (${inPercent(originalShare)})`);
    }

    // What's beyond the ends is in the first and the last bar
    const barOf = (sharpness, step) => Math.floor((Math.min(to - 1, Math.max(from, sharpness)) - from) / step);

    const rangeOf = (bar, step) => [from + bar * step, Math.min(to, from + (bar + 1) * step)];
    const acrossOf = (bar, step) => {
        const [start, end] = rangeOf(bar, step).map(placeOf);
        return [start, end - start];
    };

    // Where a click shows the eyes of a bar, or of all words if the word is null
    function drawnPlace(word, bar, step, inBar, y, placeHeight) {
        const [start, end] = rangeOf(bar, step);
        const [x, barsWidth] = acrossOf(bar, step);
        const range = `${word === null ? 'All words' : words[word].name}, ${start}${end - 1 > start ? ` to ${end - 1}` : ''}: ${inBar.length} eye${inBar.length === 1 ? '' : 's'}`;
        const button = drawn('rect', { class: 'bar-place', x, y, width: barsWidth, height: placeHeight, tabindex: 0, role: 'button', 'aria-label': range }, bars);
        const sameHere = inBar.filter(({ isSame }) => isSame).length;
        drawn('title', {}, button, `${range}, ${sameHere} of them ${sameHere === 1 ? 'gets' : 'get'} your level`);
        button.classList.toggle('is-chosen', chosen?.word === word && chosen.bar === bar);
        const showThem = () => {
            for (const other of bars.querySelectorAll('.is-chosen')) other.classList.remove('is-chosen');
            button.classList.add('is-chosen');
            choose({ word, bar, range, inBar });
        };
        button.addEventListener('click', showThem);
        button.addEventListener('keydown', event => {
            if (event.key !== 'Enter' && event.key !== ' ') return;
            event.preventDefault();
            showThem();
        });
    }

    function draw(values, step, { same, apart }, originalOutcome) {
        width = Math.max(480, place.clientWidth);
        picture.setAttribute('width', width);
        scale.replaceChildren();
        bars.replaceChildren();
        for (let sharpness = from; sharpness <= to; sharpness += 50) {
            drawn('line', { x1: placeOf(sharpness), x2: placeOf(sharpness), y1: top, y2: height, stroke: '#e3e6e9' }, scale);
            drawn('text', { x: placeOf(sharpness), y: height + 16, 'text-anchor': 'middle', fill: '#6c757d' }, scale, sharpness);
        }
        drawn('text', { x: 0, y: height + 16, fill: '#6c757d' }, scale, 'Sharpness');

        const inBars = words.map(() => new Map());
        for (const eye of counted()) {
            const sharpness = sharpnessOf(eye, values);
            const bar = barOf(sharpness, step);
            if (!inBars[eye.word].has(bar)) inBars[eye.word].set(bar, []);
            inBars[eye.word].get(bar).push({ eye, sharpness, isSame: levelOf(eye, values) === eye.word });
        }
        // Behind the bars, so a click beside them or on the scale is for the eyes of all words
        const all = Map.groupBy(inBars.flatMap(ofWord => [...ofWord]), ([bar]) => bar);
        for (const [bar, ofWords] of [...all].sort(([one], [other]) => one - other))
            drawnPlace(null, bar, step, ofWords.flatMap(([, inBar]) => inBar), top, height + 22 - top);
        const most = Math.max(1, ...inBars.flatMap(ofWord => [...ofWord.values()].map(inBar => inBar.length)));
        words.forEach(({ name }, word) => {
            const bottom = top + (word + 1) * rowHeight - 4;
            const count = counted().filter(eye => eye.word === word).length;
            drawn('text', { x: 0, y: bottom - 46, 'font-weight': 600, fill: '#212529' }, scale, name);
            drawn('text', { x: 0, y: bottom - 27, fill: '#6c757d' }, scale, `${count} eye${count === 1 ? '' : 's'}`);
            drawnShare(0, bottom - 9, 'Same level', same[word], originalOutcome.same[word]);
            if (word > 0) drawnShare(0, bottom - rowHeight + 15, 'Apart', apart[word - 1], originalOutcome.apart[word - 1]);
            drawn('line', { x1: left, x2: width - right, y1: bottom, y2: bottom, stroke: '#adb5bd' }, scale);
            for (const [bar, inBar] of [...inBars[word]].sort(([one], [other]) => one - other)) {
                const [x, barsWidth] = acrossOf(bar, step);
                const gap = barsWidth > 6 ? 1 : 0.5;
                const sameHere = inBar.filter(({ isSame }) => isSame).length;
                let y = bottom;
                for (const [type, number] of [['same-level', sameHere], ['other-level', inBar.length - sameHere]]) {
                    if (number === 0) continue;
                    const barsHeight = number / most * barHeight;
                    y -= barsHeight;
                    drawn('rect', { class: type, x: x + gap, y, width: barsWidth - 2 * gap, height: barsHeight }, bars);
                }
                drawnPlace(word, bar, step, inBar, bottom - barHeight - 8, barHeight + 8);
            }
        });
        lines.forEach((line, n) => {
            const value = values[limits[n].id];
            line.setAttribute('transform', `translate(${placeOf(Math.min(to, Math.max(from, value)))} 0)`);
            line.querySelector('text').textContent = value;
        });
    }

    const inWords = number => Math.round(number).toLocaleString('en-US');

    // The user's word where the eyes of all words are shown, and the level from the limits where it's another one. The limits can be moved meanwhile.
    function tellLevels(values) {
        for (const { place, eye } of shownLevels) {
            const level = levelOf(eye, values);
            place.replaceChildren();
            if (chosen.word === null) {
                const key = document.createElement('span');
                key.className = `level-key ${level === eye.word ? 'same' : 'other'}-level`;
                const word = document.createElement('b');
                word.textContent = words[eye.word].name;
                const line = document.createElement('div');
                line.append(key, word);
                place.append(line);
            }
            if (level === eye.word) continue;
            const line = document.createElement('div');
            line.textContent = `Limits: ${words[level].name}`;
            place.append(line);
        }
    }

    function toldOf({ sharpness, edges, isOfTheHead }) {
        const measured = Math.floor(sharpness);
        const clear = `${edges} clear edge${edges === 1 ? '' : 's'}`;
        if (edges === undefined) return `${measured} as measured`;
        return isOfTheHead ? `${measured} measured on the head, as the eye has only ${clear}` : `${measured} measured on the eye, with ${clear}`;
    }

    // Null shows none, as the eyes have moved to other bars
    function choose(bar) {
        chosen = bar;
        chosenTitle.classList.toggle('d-none', !bar);
        chosenEyes.replaceChildren();
        shownLevels = [];
        if (!bar) return;
        chosenTitle.textContent = bar.range;
        if (bar.word === null) {
            const numbers = document.createElement('span');
            numbers.className = 'small text-body-secondary ms-3';
            numbers.textContent = words.map(({ name }, word) => [name, bar.inBar.filter(({ eye }) => eye.word === word).length]).filter(([, count]) => count > 0).map(([name, count]) => `${name} ${count}`).join(', ');
            chosenTitle.append(numbers);
        }
        for (const { eye, sharpness } of bar.inBar.toSorted((one, other) => one.sharpness - other.sharpness)) {
            const shown = document.createElement('div');
            shown.className = 'eye';
            const address = `/Sharpness?${new URLSearchParams({ handler: 'Eye', sample: eye.sample, x: eye.x, y: eye.y })}`;
            for (const [isCloser, size] of [[false, '100%'], [true, '200%']]) {
                const frame = document.createElement('div');
                frame.className = `eye-picture${isCloser ? ' is-closer' : ''}`;
                const photo = document.createElement('img');
                photo.alt = `The eye at ${size}`;
                photo.loading = 'lazy';
                photo.src = address;
                frame.append(photo);
                shown.append(frame);
            }
            const about = document.createElement('div');
            about.className = 'about small';
            const level = document.createElement('div');
            about.append(level);
            shownLevels.push({ place: level, eye });
            const values = isOriginalShown ? original : changed;
            const measured = measuredOf(eye, values);
            const { Size: size, EyeSize: across, Iso: iso, Detail: detail } = eye.factors;
            const facts = [eye.words.length > 1 ? `Your words: ${eye.words.join(', ')}` : null, `Sharpness ${sharpness}`, measured.edges === undefined && Math.floor(measured.sharpness) === sharpness ? null : toldOf(measured), isAtMostSoft(eye, values) ? `At most ${words[soft].name} with so few edges` : null, size ? `Animal ${inWords(size.value)} pixels` : "Animal's size not known", across ? `Eye ${inWords(across.value)} pixels` : null, iso ? `ISO ${inWords(iso.value)}` : null, detail ? `Fine detail ${inWords(detail.value)}` : null, eye.camera, eye.lens, eye.name];
            for (const fact of facts.filter(fact => fact)) {
                const line = document.createElement('div');
                line.textContent = fact;
                about.append(line);
            }
            const message = document.createElement('div');
            message.className = 'eye-message text-danger';
            about.append(message);
            shown.append(about);
            chosenEyes.append(shown);
            TellWhyNoPicture(shown);
        }
        tellLevels(isOriginalShown ? original : changed);
        chosenTitle.scrollIntoView({ block: 'nearest' });
        chosenEyes.firstElementChild.scrollIntoView({ block: 'nearest' });
    }

    for (const slider of tried) slider.addEventListener('input', () => move(slider, Number(slider.value)));
    for (const input of [barWidth, onlyMarked]) input.addEventListener('input', () => {
        choose(null);
        show();
    });
    onlyTheEye.addEventListener('input', () => {
        choose(null);
        setChanged({ ...changed, OnlyTheEye: onlyTheEye.checked });
    });
    document.getElementById('Shown').addEventListener('click', event => {
        const button = event.target.closest('button');
        if (!button || (button.dataset.shown === 'original') === isOriginalShown) return;
        choose(null);
        isOriginalShown = !isOriginalShown;
        show();
    });
    reset.addEventListener('click', () => {
        choose(null);
        setChanged({ ...original });
    });
    new ResizeObserver(() => {
        if (Math.max(480, place.clientWidth) !== width) show();
    }).observe(place);
    ShowEyesInFullSize(chosenEyes);

    function tellWithoutSize() {
        const without = eyes.filter(eye => !eye.factors.Size).length;
        const place = document.getElementById('WithoutSize');
        place.classList.toggle('d-none', without === 0);
        place.textContent = `The size of the animal isn't known for ${without} eye${without === 1 ? '' : 's'}, as the model found another animal or none. It doesn't count there.`;
    }

    // The AI model looks at the photos whose animal's size isn't known yet, a few at a time. The rest can be used meanwhile.
    async function lookForSizes() {
        const looking = document.getElementById('Looking');
        if (!looking) return;
        const atFirst = Number(looking.dataset.missing);
        const start = performance.now();
        let missing = atFirst;
        while (missing > 0) {
            const minutes = missing < atFirst ? Math.ceil((performance.now() - start) / (atFirst - missing) * missing / 60000) : 0;
            looking.textContent = `The AI model is looking for the sizes of the animals: ${missing} photo${missing === 1 ? '' : 's'} to go${minutes ? `, about ${minutes} minute${minutes === 1 ? '' : 's'}` : ''}. The numbers change until it's done, as the size counts in them. You can use the page meanwhile.`;
            const answer = await SendToProgram('/Results/Sharpness?handler=Look', {});
            if (answer.error) {
                looking.classList.add('text-danger');
                looking.textContent = `The sizes of the animals in ${missing} photo${missing === 1 ? '' : 's'} aren't known: ${answer.error}`;
                return;
            }
            for (const eye of eyes) if (answer.sizes[eye.sample]) eye.factors.Size = answer.sizes[eye.sample];
            missing = answer.missing;
            show();
        }
        looking.remove();
        tellWithoutSize();
    }

    // Once for each eye marked, as its whole photo has to be opened
    async function measureTheEyes() {
        const atFirst = Number(measuring.dataset.missing);
        const start = performance.now();
        let missing = atFirst;
        while (missing > 0) {
            const minutes = missing < atFirst ? Math.ceil((performance.now() - start) / (atFirst - missing) * missing / 60000) : 0;
            measuring.textContent = `The marked eyes are being measured on their own: ${missing} to go${minutes ? `, about ${minutes} minute${minutes === 1 ? '' : 's'}` : ''}. "Measure only the marked eye" can be used after that.`;
            const answer = await SendToProgram('/Results/Sharpness?handler=Measure', {});
            if (answer.error) {
                measuring.classList.add('text-danger');
                measuring.textContent = `${missing} marked eye${missing === 1 ? '' : 's'} couldn't be measured on ${missing === 1 ? 'its' : 'their'} own: ${answer.error}`;
                break;
            }
            for (const eye of eyes) if (answer.eyes[eye.sample]) eye.onTheEye = answer.eyes[eye.sample];
            missing = answer.missing;
        }
        if (missing === 0) measuring.remove();
        isMeasuring = false;
        if (changed.OnlyTheEye) choose(null);
        show();
    }

    show();
    if (measuring) measureTheEyes();
    if (document.getElementById('Looking')) lookForSizes();
    else tellWithoutSize();
})();
