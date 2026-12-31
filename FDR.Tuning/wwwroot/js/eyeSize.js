// The page of the eyes whose size is marked
(() => {
    const list = document.getElementById('Eyes');
    if (!list) return;
    const eyes = [...list.querySelectorAll('.eye')];
    const side = Number(list.dataset.side);
    const least = Number(list.dataset.least);

    // The marks are lines in the photo's pixels, from the eye's place in the middle, the same in both pictures
    for (const picture of list.querySelectorAll('.eye-picture')) {
        const seen = side / picture.dataset.zoom;
        const drawing = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        drawing.setAttribute('viewBox', `${-seen / 2} ${-seen / 2} ${seen} ${seen}`);
        for (const name of ['around', 'line']) {
            const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
            path.setAttribute('class', name);
            drawing.append(path);
        }
        picture.append(drawing);
    }

    const placeOf = n => [Number(eyes[n].dataset.x), Number(eyes[n].dataset.y)];
    const lengthOf = ([fromX, fromY, toX, toY]) => Math.hypot(toX - fromX, toY - fromY);

    function draw(n, line) {
        let path = '';
        if (line) {
            const [fromX, fromY, toX, toY] = line;
            // Across its ends
            const [x, y] = [(fromY - toY) * 0.12, (toX - fromX) * 0.12];
            path = `M${fromX} ${fromY}L${toX} ${toY}M${fromX - x} ${fromY - y}L${fromX + x} ${fromY + y}M${toX - x} ${toY - y}L${toX + x} ${toY + y}`;
        }
        for (const one of eyes[n].querySelectorAll('path')) one.setAttribute('d', path);
        eyes[n].querySelector('.eye-size').textContent = line ? `${Math.round(lengthOf(line))} pixels` : '';
    }

    function show(n) {
        const mark = kept.of(n);
        const [x, y] = placeOf(n);
        const line = mark?.longest;
        draw(n, line ? [line.fromX - x, line.fromY - y, line.toX - x, line.toY - y] : null);
        const button = eyes[n].querySelector('button');
        const cantTell = mark !== null && !line;
        button.classList.toggle('active', cantTell);
        button.setAttribute('aria-pressed', cantTell);
    }

    const kept = MakeKeptEyes(list, eyes, JSON.parse(document.getElementById('Marks').textContent), content => ({ address: '/EyeSize?handler=Mark', content }), show);
    eyes.forEach((_, n) => show(n));

    let drag = null;

    function placeIn(picture, event) {
        const { left, top, width, height } = picture.getBoundingClientRect();
        const seen = side / picture.dataset.zoom;
        return [(event.clientX - left) / width, (event.clientY - top) / height].map(share => (Math.min(1, Math.max(0, share)) - 0.5) * seen);
    }

    list.addEventListener('pointerdown', event => {
        const picture = event.target.closest('.eye-picture');
        // An eye that isn't shown can't be marked
        if (!picture || event.button !== 0 || !picture.querySelector('img').naturalWidth) return;
        event.preventDefault();
        picture.setPointerCapture(event.pointerId);
        const start = placeIn(picture, event);
        drag = { picture, n: eyes.indexOf(picture.closest('.eye')), start, line: [...start, ...start] };
    });
    list.addEventListener('pointermove', event => {
        if (!drag) return;
        drag.line = [...drag.start, ...placeIn(drag.picture, event)];
        draw(drag.n, drag.line);
    });
    list.addEventListener('pointerup', () => {
        if (!drag) return;
        const { n, line } = drag;
        drag = null;
        if (lengthOf(line) < least) {
            show(n);
            return;
        }
        const [x, y] = placeOf(n);
        const [fromX, fromY, toX, toY] = line.map((value, end) => Math.round(10 * (value + (end % 2 ? y : x))) / 10);
        kept.keep(n, { longest: { fromX, fromY, toX, toY } });
    });
    list.addEventListener('pointercancel', () => {
        if (!drag) return;
        const { n } = drag;
        drag = null;
        show(n);
    });

    list.addEventListener('click', event => {
        const button = event.target.closest('button');
        if (button) kept.keep(eyes.indexOf(button.closest('.eye')), { longest: null });
    });
})();
