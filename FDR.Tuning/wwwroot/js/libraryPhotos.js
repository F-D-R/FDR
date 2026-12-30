// The page of the library's photos, with what was found in each drawn over the larger view
(() => {
    const list = document.getElementById('LibraryPhotos');
    if (!list) return;
    for (const field of document.querySelectorAll('[data-bs-toggle="tooltip"]')) new bootstrap.Tooltip(field);
    const photos = [...list.querySelectorAll('[data-n]')];
    for (const picture of list.querySelectorAll('img')) picture.addEventListener('error', () => ShowWhyNoPicture(picture));

    const large = document.getElementById('LargePhoto');
    const template = document.getElementById('MarksTemplate').content;
    const marks = template.querySelector('.marks');
    const bar = template.querySelector('.marks-bar');
    const about = bar.querySelector('.marks-about');
    large.querySelector('.modal-content').append(bar);

    // The marks that are turned off stay so on the next photos, and the next time
    const savedAs = 'marksTurnedOff';
    const turnedOff = new Set((localStorage.getItem(savedAs) ?? '').split(' ').filter(mark => mark !== ''));

    // What was found in each photo, or the request for it
    const found = new Map();
    const asked = new Map();
    let shown = null;
    let waiting = null;

    function shapeOf(name, attributes, isDoubtful) {
        return ['mark-edge', 'mark-line'].map(part => {
            const shape = document.createElementNS('http://www.w3.org/2000/svg', name);
            for (const [attribute, value] of Object.entries(attributes)) shape.setAttribute(attribute, value);
            shape.classList.add(part);
            shape.classList.toggle('is-doubtful', isDoubtful);
            return shape;
        });
    }

    function groupOf(mark, shapes) {
        const group = document.createElementNS('http://www.w3.org/2000/svg', 'g');
        group.dataset.mark = mark;
        group.append(...shapes.flat());
        return group;
    }

    // Four lines around an eye, so it isn't covered, and slanting ones around the second spot that looks like one
    function crossOf({ x, y }, size, isSecond) {
        const directions = isSecond ? [[0.5, 0.5], [-0.5, 0.5], [0.5, -0.5], [-0.5, -0.5]] : [[1, 0], [-1, 0], [0, 1], [0, -1]];
        const inner = size * 0.4;
        return { d: directions.map(([across, down]) => `M${x + across * inner} ${y + down * inner}L${x + across * size} ${y + down * size}`).join('') };
    }

    function draw({ width, height, focus, head, eyes }) {
        const crossSize = Math.max(width, height) * 0.015;
        marks.setAttribute('viewBox', `0 0 ${width} ${height}`);
        marks.replaceChildren(
            groupOf('focus', focus.map(box => shapeOf('rect', { x: box.x - box.width / 2, y: box.y - box.height / 2, width: box.width, height: box.height }, false))),
            // Of the head's area
            groupOf('head', head ? [shapeOf('circle', { cx: head.x, cy: head.y, r: head.size / Math.sqrt(Math.PI) }, !head.isClear)] : []),
            groupOf('eye', eyes.map((eye, n) => shapeOf('path', crossOf(eye, crossSize, n > 0), false))));
        showTurnedOn();
    }

    function showTurnedOn() {
        for (const group of marks.children) group.classList.toggle('d-none', turnedOff.has(group.dataset.mark));
        for (const button of bar.querySelectorAll('[data-mark]')) {
            button.classList.toggle('active', !turnedOff.has(button.dataset.mark));
            button.setAttribute('aria-pressed', !turnedOff.has(button.dataset.mark));
        }
    }

    function turn(mark) {
        if (!turnedOff.delete(mark)) turnedOff.add(mark);
        localStorage.setItem(savedAs, [...turnedOff].join(' '));
        showTurnedOn();
    }

    function show() {
        const findings = found.get(shown);
        about.classList.toggle('text-warning', findings?.error !== undefined);
        if (findings && !findings.error) {
            draw(findings);
            about.textContent = findings.about.join(' · ');
        } else {
            marks.replaceChildren();
            about.textContent = findings?.error ?? 'Looking…';
        }
    }

    // The program looks at one photo at a time, so only the ones that are still needed are asked for, in their order
    async function ask(needed) {
        for (const [n, request] of asked)
            if (!needed.includes(n)) {
                asked.delete(n);
                request.abort();
            }
        const n = needed.find(one => !found.has(one));
        if (n === undefined || asked.has(n)) return;
        const request = new AbortController();
        asked.set(n, request);
        let findings;
        try {
            const answer = await fetch(photos[n].dataset.findings, { signal: request.signal });
            findings = answer.ok ? await answer.json() : { error: "It couldn't be looked at: reload the page." };
        } catch {
            findings = { error: "The program isn't running" };
        }
        if (asked.get(n) !== request) return;
        asked.delete(n);
        found.set(n, findings);
        if (n === shown) show();
        ask(needed);
    }

    large.addEventListener('keydown', event => {
        const mark = { f: 'focus', h: 'head', e: 'eye' }[event.key.toLowerCase()];
        if (!mark || event.repeat || event.altKey || event.ctrlKey || event.shiftKey || event.metaKey) return;
        event.preventDefault();
        turn(mark);
    });
    for (const button of bar.querySelectorAll('[data-mark]')) button.addEventListener('click', () => turn(button.dataset.mark));
    showTurnedOn();

    MakePhotosLarge(list, {
        photoOf: n => ({ baseName: photos[n].dataset.name, time: photos[n].dataset.time ?? '', folder: photos[n].dataset.folder ?? '', photo: photos[n].querySelector('.small-photo').href }),
        numbersOf: () => photos.map(photo => Number(photo.dataset.n)),
        over: marks,
        showing: (n, ahead) => {
            shown = n;
            show();
            clearTimeout(waiting);
            // Not for each photo of quick steps
            waiting = setTimeout(() => ask([n, ...ahead]), 150);
        },
        closed: last => {
            shown = null;
            clearTimeout(waiting);
            ask([]);
            const link = photos[last].querySelector('.small-photo');
            link.scrollIntoView({ block: 'nearest' });
            return link;
        }
    });
})();
