// The page of the eyes whose sharpness is judged
(() => {
    const list = document.getElementById('Eyes');
    if (!list) return;
    const eyes = [...list.querySelectorAll('.eye')];

    function show(n) {
        for (const button of eyes[n].querySelectorAll('button[data-sharpness]')) {
            const isChosen = button.dataset.sharpness === kept.of(n);
            button.classList.toggle('active', isChosen);
            button.setAttribute('aria-pressed', isChosen);
        }
    }

    const kept = MakeKeptEyes(list, eyes, eyes.map(eye => eye.dataset.sharpness || null), sharpness => ({ address: '/Sharpness?handler=Judge', content: { sharpness } }), show);
    eyes.forEach((_, n) => show(n));

    list.addEventListener('click', event => {
        const button = event.target.closest('button');
        if (!button) return;
        const eye = button.closest('.eye');
        if (button.classList.contains('lighter')) {
            ShowEyeLighter(eye, button);
            return;
        }
        const n = eyes.indexOf(eye);
        if (kept.of(n) !== button.dataset.sharpness) kept.keep(n, button.dataset.sharpness);
    });
})();
