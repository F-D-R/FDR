// What was found in a photo, drawn over the larger view, with the buttons and the keys that turn each part off and on. Both come from the page's
// MarksTemplate.
function MakeMarks() {
    const template = document.getElementById('MarksTemplate').content;
    const marks = template.querySelector('.marks');
    const bar = template.querySelector('.marks-bar');

    // The ones that are turned off stay so on the next photos, and the next time
    const savedAs = 'marksTurnedOff';
    const turnedOff = new Set((localStorage.getItem(savedAs) ?? '').split(' ').filter(mark => mark !== ''));

    function shapeOf(name, attributes, isDoubtful) {
        return ['mark-edge', 'mark-line'].map(part => {
            const shape = document.createElementNS('http://www.w3.org/2000/svg', name);
            for (const [attribute, value] of Object.entries(attributes)) shape.setAttribute(attribute, value);
            shape.classList.add(part);
            shape.classList.toggle('is-doubtful', isDoubtful);
            return shape;
        });
    }

    function groupOf(mark, shapes, isGiven = false) {
        const group = document.createElementNS('http://www.w3.org/2000/svg', 'g');
        group.dataset.mark = mark;
        group.classList.toggle('is-given', isGiven);
        group.append(...shapes.flat());
        return group;
    }

    // Four lines around an eye, so it isn't covered, and slanting ones around the second spot that looks like one
    function crossOf({ x, y }, inner, length, isSecond = false) {
        const directions = isSecond ? [[0.5, 0.5], [-0.5, 0.5], [0.5, -0.5], [-0.5, -0.5]] : [[1, 0], [-1, 0], [0, 1], [0, -1]];
        const outer = inner + length;
        return shapeOf('path', { d: directions.map(([across, down]) => `M${x + across * inner} ${y + down * inner}L${x + across * outer} ${y + down * outer}`).join('') }, false);
    }

    const boxOf = box => shapeOf('rect', { x: box.x - box.width / 2, y: box.y - box.height / 2, width: box.width, height: box.height }, false);

    // With the places the user clicked, null without them
    function draw({ width, height, focus, found, measured, others }, givenHead, ...givenEyes) {
        const crossSize = Math.max(width, height) * 0.015;
        const [inner, length] = [crossSize * 0.4, crossSize * 0.6];
        // Of the head's area
        const radius = found ? found.head.size / Math.sqrt(Math.PI) : crossSize * 2;
        marks.setAttribute('viewBox', `0 0 ${width} ${height}`);
        const groups = [groupOf('focus', focus.map(boxOf)), groupOf('others', others.map(boxOf))];
        if (found) {
            const { head, eyes } = found;
            groups.push(
                groupOf('head', [shapeOf('circle', { cx: head.x, cy: head.y, r: radius }, !head.isClear)]),
                // The first one's lines start at the square that's measured
                groupOf('eye', eyes.map((eye, n) => n > 0 ? crossOf(eye, inner, length, true) : crossOf(eye, measured.width / 2, length))),
                groupOf('measured', [boxOf(measured)]));
        }
        if (givenHead) groups.push(groupOf('head', [shapeOf('circle', { cx: givenHead.x, cy: givenHead.y, r: radius }, false)], true));
        for (const eye of givenEyes) if (eye) groups.push(groupOf('eye', [crossOf(eye, inner, length)], true));
        marks.replaceChildren(...groups);
        showTurnedOn();
    }

    function showTurnedOn() {
        for (const group of marks.children) group.classList.toggle('d-none', turnedOff.has(group.dataset.mark === 'measured' ? 'eye' : group.dataset.mark));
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

    // False if it isn't one of theirs
    function turnByKey(key) {
        const mark = { f: 'focus', h: 'head', e: 'eye', o: 'others' }[key];
        if (!mark) return false;
        turn(mark);
        return true;
    }

    for (const button of bar.querySelectorAll('[data-mark]')) button.addEventListener('click', () => turn(button.dataset.mark));
    showTurnedOn();
    return { marks, bar, about: bar.querySelector('.marks-about'), draw, clear: () => marks.replaceChildren(), turnByKey };
}

// What the model finds in the photos, by their numbers. The program looks at one photo at a time, so only the ones that are still needed are asked for,
// in their order.
function MakeFinder(addressOf, ready) {
    const answers = new Map();
    const asked = new Map();

    async function ask(needed) {
        for (const [n, request] of asked)
            if (!needed.includes(n)) {
                asked.delete(n);
                request.abort();
            }
        const n = needed.find(one => !answers.has(one));
        if (n === undefined || asked.has(n)) return;
        const request = new AbortController();
        asked.set(n, request);
        let findings;
        try {
            const answer = await fetch(addressOf(n), { signal: request.signal });
            findings = answer.ok ? await answer.json() : { error: "It couldn't be looked at: reload the page." };
        } catch {
            findings = { error: "The program isn't running" };
        }
        if (asked.get(n) !== request) return;
        asked.delete(n);
        answers.set(n, findings);
        ready(n);
        ask(needed);
    }

    return { ask, answerOf: n => answers.get(n), findingsOf: n => answers.get(n)?.error === undefined ? answers.get(n) : undefined };
}
