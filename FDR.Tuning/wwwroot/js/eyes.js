// The pictures of the eyes, at 100% and at 200%, on the pages that show them

// One of the screen's pixels for each of the photo's, whatever the screen's scaling and the browser's zoom
function ShowEyesInFullSize(list) {
    const show = () => list.style.setProperty('--side', `${list.dataset.side / devicePixelRatio}px`);
    show();
    window.addEventListener('resize', show);
}

// Why a picture can't be shown is the program's answer
function TellWhyNoPicture(eye) {
    const picture = eye.querySelector('.eye-picture img');
    const message = eye.querySelector('.eye-message');
    const tell = async () => {
        try {
            message.textContent = await (await fetch(picture.src)).text();
        } catch {
            message.textContent = "The program isn't running.";
        }
    };
    if (picture.complete && picture.naturalWidth === 0) tell();
    else picture.addEventListener('error', tell);
}

// Both pictures of an eye a step lighter, after the last step as they were
function ShowEyeLighter(eye, button) {
    const steps = 3;
    const step = (Number(eye.dataset.lighter ?? 0) + 1) % (steps + 1);
    if (step > 0) eye.dataset.lighter = step;
    else delete eye.dataset.lighter;
    button.classList.toggle('active', step > 0);
    button.querySelector('.step').textContent = step > 0 ? step : '';
}

// A list of eyes the user says something about. Each is saved at once, and the numbers above the list follow.
function MakeKeptEyes(list, eyes, starting, save, show) {
    const countDone = document.getElementById('CountDone');
    const countToDo = document.getElementById('CountToDo');

    function tellHowMany() {
        const more = kept.count() - countAtFirst;
        countDone.textContent = Number(countDone.dataset.count) + more;
        countToDo.textContent = Number(countToDo.dataset.count) - more;
        for (const told of document.querySelectorAll('.when-all-done')) told.classList.toggle('d-none', Number(countToDo.textContent) > 0);
    }

    const kept = MakeKept(eyes.map((_, n) => [n, starting[n]]), async (n, value) => {
        const { id, x, y } = eyes[n].dataset;
        const { address, content } = save(value);
        return (await SendToProgram(address, { sample: id, x: Number(x), y: Number(y), ...content })).error;
    }, {
        changed: n => {
            show(n);
            tellHowMany();
        },
        failed: (n, error) => eyes[n].querySelector('.eye-message').textContent = `It wasn't saved: ${error}`
    });
    const countAtFirst = kept.count();

    ShowEyesInFullSize(list);
    for (const eye of eyes) TellWhyNoPicture(eye);

    // The next ones are chosen by what's saved
    document.getElementById('NextEyes')?.addEventListener('click', async event => {
        event.preventDefault();
        const { href } = event.currentTarget;
        await kept.whenSaved();
        location.assign(href);
    });

    return {
        of: kept.of,
        whenSaved: kept.whenSaved,
        keep: (n, value) => {
            eyes[n].querySelector('.eye-message').textContent = '';
            kept.keep(n, value);
        }
    };
}
