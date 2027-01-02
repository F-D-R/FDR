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
    const whatsMeasured = [...document.querySelectorAll('input[name="Measured"]')];
    const measuredAt = document.getElementById('MeasuredAt');
    const barWidth = document.getElementById('BarWidth');
    const aroundStep = Number(document.getElementById('Around').step);
    const sameLevel = document.getElementById('SameLevel');
    const reset = document.getElementById('Reset');
    const tried = [...limits, ...factors, ...eyeSettings];
    const chosenTitle = document.getElementById('ChosenTitle');
    const chosenEyes = document.getElementById('ChosenEyes');
    const [from, to] = [100, 450];
    const [left, right, top, rowHeight, barHeight] = [158, 12, 26, 96, 72];

    // By the ids of the sliders, and what's measured. It starts as Measure does it now, and the original is its former way.
    const start = { ...Object.fromEntries(tried.map(slider => [slider.id, Number(slider.dataset.start)])), Measured: 'found' };
    const original = { ...start, ...Object.fromEntries(tried.filter(slider => slider.dataset.original).map(slider => [slider.id, Number(slider.dataset.original)])), Measured: 'square' };
    const keptAs = 'SharpnessResults';
    const kept = JSON.parse(sessionStorage.getItem(keptAs) ?? '{}');
    let changed = Object.fromEntries(Object.entries(start).map(([id, value]) => [id, kept[id] ?? value]));
    let isOriginalShown = false;
    const finding = document.getElementById('Finding');
    let isFinding = !!finding;
    let chosen = null;
    let shownLevels = [];
    let masks = 0;

    const canBeMeasured = { square: () => true, found: () => isFinding || eyes.some(eye => eye.found) };
    if (!canBeMeasured[changed.Measured]?.()) changed.Measured = canBeMeasured.found() ? 'found' : 'square';

    // Null if it isn't counted. How many edges the eye itself has doesn't change with how far around it is measured.
    function measuredOf(eye, values) {
        if (values.Measured === 'square') return { sharpness: eye.sharpness };
        const around = eye.found?.isAtTheEye ? eye.found.around : [];
        const at = around[values.Around / aroundStep];
        if (!at || at.sharpness === null || at.edges < values.LeastEdges) return null;
        return { ...at, edgesOfTheEye: around[0].edges };
    }

    const eyeSizeOf = eye => eye.found?.isAtTheEye ? eye.found.size : null;
    const factorOf = { Size: eye => eye.size, EyeSize: eyeSizeOf };

    // The same ones for the numbers in brackets
    const counted = () => eyes.filter(eye => measuredOf(eye, changed));

    // As Measure counts, in whole thousandths
    const sharpnessOf = (eye, values) => Math.floor(measuredOf(eye, values).sharpness + factors.reduce((sum, { id }) => {
        const factor = factorOf[id](eye);
        return sum + (factor ? Math.round(values[id] * factor.counts) : 0);
    }, 0));
    const isAtMostSoft = (eye, values) => measuredOf(eye, values).edgesOfTheEye < values.MoreThanSoftFrom;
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
        setChanged(values);
    }

    // The words can only be compared on the ones measured
    function tellMeasured(values) {
        document.getElementById('OnTheEye').classList.toggle('d-none', values.Measured === 'square');
        for (const choice of whatsMeasured) {
            choice.checked = choice.value === values.Measured;
            choice.disabled = isOriginalShown || !canBeMeasured[choice.value]();
        }
        if (values.Measured === 'square') return;
        const measured = eyes.filter(eye => measuredOf(eye, values));
        const notFound = eyes.filter(eye => eye.found && !eye.found.isAtTheEye).length;
        const tooFewEdges = eyes.filter(eye => eye.found?.isAtTheEye).length - measured.length;
        const facts = [`Counted: ${measured.length}`, `Eye not found: ${notFound}, too few edges: ${tooFewEdges}`, values.MoreThanSoftFrom > 0 ? `At most ${words[soft].name}: ${measured.filter(eye => isAtMostSoft(eye, values)).length}` : null];
        measuredAt.textContent = facts.filter(fact => fact).join('\n');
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
            slider.labels[0].querySelector('.start').classList.toggle('invisible', isOriginalShown);
        }
        tellMeasured(values);
        reset.disabled = isOriginalShown || Object.keys(start).every(id => changed[id] === start[id]);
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

    const toldOf = ({ sharpness, edges }) => `${Math.floor(sharpness)} ${edges === undefined ? 'as measured' : `measured on the eye, with ${edges} edge point${edges === 1 ? '' : 's'}`}`;

    // The outline found and how far around it is measured, on the part of the photo with the eye in its middle
    function drawPlaceFound(eye, frame, around) {
        const side = Number(chosenEyes.dataset.side);
        const cell = Number(chosenEyes.dataset.cell);
        const { left, top, rows, radius } = eye.found;
        const belongs = (column, row) => rows[row]?.[column] === '#';
        const cells = rows.flatMap((cellsOfRow, row) => [...cellsOfRow].map((_, column) => ({ column, row, x: left - eye.x + side / 2 + column * cell, y: top - eye.y + side / 2 + row * cell }))).filter(({ column, row }) => belongs(column, row));
        const borders = cells.map(({ column, row, x, y }) => [
            belongs(column, row - 1) ? '' : `M${x} ${y}h${cell}`,
            belongs(column, row + 1) ? '' : `M${x} ${y + cell}h${cell}`,
            belongs(column - 1, row) ? '' : `M${x} ${y}v${cell}`,
            belongs(column + 1, row) ? '' : `M${x + cell} ${y}v${cell}`
        ].join('')).join('');
        const outline = drawn('svg', { class: 'found-place', viewBox: `0 0 ${side} ${side}`, 'aria-hidden': true }, frame);
        const beyond = radius * around / 100;
        if (beyond > 0) {
            const whole = { x: 0, y: 0, width: side, height: side };
            const id = `Around_${++masks}`;
            const mask = drawn('mask', { id, maskUnits: 'userSpaceOnUse', ...whole }, outline);
            drawn('rect', { ...whole, fill: '#fff' }, mask);
            drawn('path', { d: cells.map(({ x, y }) => `M${x} ${y}h${cell}v${cell}h${-cell}z`).join(''), fill: '#000' }, mask);
            drawn('path', { d: borders, stroke: '#000', 'stroke-width': 2 * beyond, 'stroke-linecap': 'round' }, mask);
            // 1.5 pixels of the page, as a pixel of the photo is one of the screen's at 100%
            const line = 1.5 * devicePixelRatio / (frame.classList.contains('is-closer') ? 2 : 1);
            drawn('path', { class: 'around', d: borders, 'stroke-width': 2 * (beyond + line), mask: `url(#${id})` }, outline);
        }
        for (let line = 0; line < 2; line++) drawn('path', { class: 'outline', d: borders }, outline);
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
            const eyeSize = eyeSizeOf(eye);
            if (values.Measured === 'found') for (const frame of shown.querySelectorAll('.eye-picture')) drawPlaceFound(eye, frame, values.Around);
            const facts = [eye.words.length > 1 ? `Your words: ${eye.words.join(', ')}` : null, `Sharpness ${sharpness}`, measured.edges === undefined && Math.floor(measured.sharpness) === sharpness ? null : toldOf(measured), isAtMostSoft(eye, values) ? `At most ${words[soft].name} with ${measured.edgesOfTheEye === measured.edges ? 'so few edges' : `only ${measured.edgesOfTheEye} in the outline`}` : null, eye.size ? `Animal ${inWords(eye.size.value)} pixels` : "Animal's size not known", eyeSize ? `Eye ${inWords(eyeSize.value)} pixels` : "Eye's size not known", eye.camera, eye.lens, eye.name];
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
    barWidth.addEventListener('input', () => {
        choose(null);
        show();
    });
    for (const choice of whatsMeasured) choice.addEventListener('input', () => {
        choose(null);
        setChanged({ ...changed, Measured: choice.value });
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
        setChanged({ ...start });
    });
    new ResizeObserver(() => {
        if (Math.max(480, place.clientWidth) !== width) show();
    }).observe(place);
    ShowEyesInFullSize(chosenEyes);

    function tellWithoutSize() {
        const without = eyes.filter(eye => !eye.size).length;
        const place = document.getElementById('WithoutSize');
        place.classList.toggle('d-none', without === 0);
        place.textContent = `The size of the animal isn't known for ${without} eye${without === 1 ? '' : 's'}, as the model found another animal or none. It doesn't count there.`;
    }

    // What isn't kept yet, a few at a time. The rest of the page can be used meanwhile.
    async function askForTheRest(place, handler, { tell, whyNot, take }) {
        const atFirst = Number(place.dataset.missing);
        const start = performance.now();
        let missing = atFirst;
        while (missing > 0) {
            const minutes = missing < atFirst ? Math.ceil((performance.now() - start) / (atFirst - missing) * missing / 60000) : 0;
            place.textContent = tell(missing, minutes ? `, about ${minutes} minute${minutes === 1 ? '' : 's'}` : '');
            const answer = await SendToProgram(`/Results/Sharpness?handler=${handler}`, {});
            if (answer.error) {
                place.classList.add('text-danger');
                place.textContent = `${whyNot(missing)}: ${answer.error}`;
                return;
            }
            missing = answer.missing;
            take(answer);
        }
        place.remove();
    }

    // The AI model looks at the photos for both, one after the other
    async function askTheModel() {
        const looking = document.getElementById('Looking');
        if (looking && finding) finding.textContent = 'It looks for the eyes after that.';
        if (looking) await askForTheRest(looking, 'Look', {
            tell: (missing, time) => `The AI model is looking for the sizes of the animals: ${missing} photo${missing === 1 ? '' : 's'} to go${time}. The numbers change until it's done, as the size counts in them. You can use the page meanwhile.`,
            whyNot: missing => `The sizes of the animals in ${missing} photo${missing === 1 ? '' : 's'} aren't known`,
            take: ({ sizes }) => {
                for (const eye of eyes) if (sizes[eye.sample]) eye.size = sizes[eye.sample];
                show();
            }
        });
        if (!looking || !looking.isConnected) tellWithoutSize();
        if (!finding) return;
        await askForTheRest(finding, 'Find', {
            tell: (missing, time) => `The AI model is looking for the eyes: ${missing} photo${missing === 1 ? '' : 's'} to go${time}. The numbers change until it's done, as only the eyes found are counted. You can use the page meanwhile.`,
            whyNot: missing => `The AI model couldn't look for the eye in ${missing} photo${missing === 1 ? '' : 's'}`,
            take: ({ eyes: found }) => {
                for (const eye of eyes) if (found[eye.sample]) eye.found = found[eye.sample];
                show();
            }
        });
        isFinding = false;
        show();
    }

    show();
    askTheModel();
})();
