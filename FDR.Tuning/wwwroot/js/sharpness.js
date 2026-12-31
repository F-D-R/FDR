// The page of the eyes whose sharpness is judged
(() => {
    const list = document.getElementById('Eyes');
    if (!list) return;
    const eyes = [...list.querySelectorAll('.eye')];
    const countJudged = document.getElementById('CountJudged');
    const countNotJudged = document.getElementById('CountNotJudged');

    ShowEyesInFullSize(list);

    async function save(n, sharpness) {
        const { id, x, y } = eyes[n].dataset;
        return (await SendToProgram('/Sharpness?handler=Judge', { sample: id, x: Number(x), y: Number(y), sharpness })).error;
    }

    function show(n) {
        for (const button of eyes[n].querySelectorAll('button')) {
            const isChosen = button.dataset.sharpness === kept.of(n);
            button.classList.toggle('active', isChosen);
            button.setAttribute('aria-pressed', isChosen);
        }
    }

    function tellHowMany() {
        const more = kept.count() - countAtFirst;
        countJudged.textContent = Number(countJudged.dataset.count) + more;
        countNotJudged.textContent = Number(countNotJudged.dataset.count) - more;
        document.getElementById('AllJudged')?.classList.toggle('d-none', Number(countNotJudged.textContent) > 0);
    }

    const kept = MakeKept(eyes.map((eye, n) => [n, eye.dataset.sharpness || null]), save, {
        changed: n => {
            show(n);
            tellHowMany();
        },
        failed: (n, error) => eyes[n].querySelector('.eye-message').textContent = `It wasn't saved: ${error}`
    });
    const countAtFirst = kept.count();
    eyes.forEach((_, n) => show(n));

    list.addEventListener('click', event => {
        const button = event.target.closest('button');
        if (!button) return;
        const eye = button.closest('.eye');
        const n = eyes.indexOf(eye);
        if (kept.of(n) === button.dataset.sharpness) return;
        eye.querySelector('.eye-message').textContent = '';
        kept.keep(n, button.dataset.sharpness);
    });

    for (const eye of eyes) TellWhyNoPicture(eye);

    // The next ones are chosen by what's saved
    document.getElementById('NextEyes')?.addEventListener('click', async event => {
        event.preventDefault();
        const { href } = event.currentTarget;
        await kept.whenSaved();
        location.assign(href);
    });
})();
