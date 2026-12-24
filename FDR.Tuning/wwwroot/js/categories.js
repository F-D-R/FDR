// The Categories page
(() => {
    const choices = document.getElementById('Choices');
    if (!choices) return;
    const source = document.getElementById('Source');

    // Only what counts for the chosen source, and in the address only what's chosen
    function showChoices() {
        document.querySelectorAll('[data-source]').forEach(part => part.classList.toggle('d-none', part.dataset.source !== source.value));
    }
    source.addEventListener('change', showChoices);
    showChoices();
    choices.addEventListener('submit', () => {
        choices.querySelectorAll('[name]').forEach(field => field.disabled = !field.value.trim() || !!field.closest('[data-source].d-none'));
    });
    // Back from another page the fields can still be off
    window.addEventListener('pageshow', () => choices.querySelectorAll('[name]').forEach(field => field.disabled = false));

    const list = document.getElementById('Photos');
    if (!list) return;
    const answers = document.getElementById('Answers');
    const forAll = document.getElementById('ForAll');
    const large = document.getElementById('Large');
    const token = answers.elements['__RequestVerificationToken'].value;
    const photosOf = () => [...list.querySelectorAll('.photo')];
    const nameOf = answer => answers.querySelector(`[data-answer="${answer}"] span`).textContent;
    const addressOf = (handler, photo) => `/Categories?handler=${handler}&photos=${list.dataset.photos}&place=${photo.dataset.place}`;
    const saving = new Set();
    let chosen = null;
    let goingOn = false;

    function show(photo) {
        const { answer, isSaving, error } = photo.dataset;
        const badge = photo.querySelector('.photo-answer');
        badge.textContent = answer ? nameOf(answer) + (isSaving ? ' …' : '') : '';
        badge.className = `photo-answer badge ${!answer ? 'd-none' : isSaving ? 'text-bg-secondary' : answer === 'Skip' ? 'text-bg-danger' : 'text-bg-primary'}`;
        const problem = photo.querySelector('.photo-error');
        problem.textContent = error ?? '';
        problem.classList.toggle('d-none', !error);
        photo.classList.toggle('is-chosen', photo === chosen);
        const photos = photosOf();
        const count = document.getElementById('Count');
        if (!count.dataset.place) count.textContent = `${photos.filter(one => one.dataset.answer).length} of ${photos.length} answered`;
    }

    function choose(photo, scrolls) {
        const before = chosen;
        chosen = photo;
        if (before) show(before);
        if (!photo) return;
        show(photo);
        if (scrolls) photo.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
        if (!large.classList.contains('d-none')) showLarge();
    }

    function showLarge() {
        const picture = chosen?.querySelector('img');
        large.classList.toggle('d-none', !picture);
        if (picture) large.firstElementChild.src = picture.src;
    }

    const closeLarge = () => large.classList.add('d-none');

    // The next one without an answer, from the start again after the last one. One that's still loading too, as the frame left on
    // the photo before would have the next key change its answer.
    function goOn() {
        const photos = photosOf();
        const place = photos.indexOf(chosen);
        const next = [...photos.slice(place + 1), ...photos.slice(0, place)].find(photo => !photo.dataset.answer && (photo.dataset.isReady || !photo.dataset.error));
        if (next) {
            choose(next, true);
            return;
        }
        show(chosen);
        if (photos.every(photo => photo.dataset.answer)) {
            closeLarge();
            document.getElementById('Next').focus();
        }
    }

    // How many samples have an answer, under its button
    function count(answer, more) {
        const number = answer && answers.querySelector(`[data-count-of="${answer}"]`);
        if (!number) return;
        number.dataset.count = Number(number.dataset.count) + more;
        number.textContent = Number(number.dataset.count).toLocaleString('en-US');
    }

    // The answers of a photo go one after the other, so the last one counts
    function give(photo, answer) {
        const before = photo.dataset.answer;
        delete photo.dataset.error;
        delete photo.dataset.wasTold;
        photo.dataset.answer = answer;
        photo.dataset.isSaving = 'true';
        const sent = (photo.sent ?? Promise.resolve()).then(async () => {
            let result;
            try {
                const response = await fetch(addressOf('Answer', photo), { method: 'POST', headers: { RequestVerificationToken: token }, body: new URLSearchParams({ given: answer }) });
                result = response.ok ? await response.json() : { error: `the program answered ${response.status}` };
            } catch {
                result = { error: "the program doesn't answer" };
            }
            if (!result.error) {
                count(photo.dataset.saved, -1);
                count(answer, 1);
                photo.dataset.saved = answer;
            }
            if (photo.sent !== sent) return;
            delete photo.dataset.isSaving;
            if (result.error) {
                photo.dataset.error = `Not saved: ${result.error}`;
                if (photo.dataset.saved) photo.dataset.answer = photo.dataset.saved;
                else delete photo.dataset.answer;
            }
            show(photo);
        });
        photo.sent = sent;
        saving.add(sent);
        sent.finally(() => saving.delete(sent));
        if (before !== answer) show(photo);
    }

    const restOf = () => photosOf().filter(photo => !photo.dataset.answer && photo.dataset.isReady);

    // The photos the next answer is for have the frame, as + is beside Enter and pressed by mistake now and then
    function setForAll(isOn) {
        forAll.checked = isOn && restOf().length > 0;
        list.classList.toggle('is-for-all', forAll.checked);
    }

    function answer(value) {
        if (forAll.checked) {
            const rest = restOf();
            setForAll(false);
            rest.forEach(photo => give(photo, value));
        } else if (chosen?.dataset.isReady) {
            give(chosen, value);
        } else {
            return;
        }
        goOn();
    }

    async function load(photo) {
        let found;
        try {
            const response = await fetch(addressOf('Photo', photo));
            found = response.ok ? await response.json() : { error: `The program answered ${response.status}.` };
        } catch {
            found = { error: "The program doesn't answer." };
        }
        if (found.isMissing) {
            photo.parentElement.remove();
            document.getElementById('NoPhotos').classList.toggle('d-none', photosOf().length > 0);
            if (chosen === photo) choose(photosOf()[0] ?? null, false);
            return;
        }
        const box = photo.querySelector('.photo-picture');
        if (found.error) {
            box.innerHTML = '<span class="fa fa-triangle-exclamation"></span>';
            photo.dataset.error = found.error;
        } else {
            const picture = document.createElement('img');
            picture.alt = '';
            picture.src = addressOf('Picture', photo);
            box.replaceChildren(picture);
            photo.querySelector('.photo-name').textContent = found.name;
            photo.querySelector('.photo-taken').textContent = found.taken ?? '';
            photo.title = found.details;
            photo.dataset.isReady = 'true';
            if (found.answer && !photo.dataset.answer) photo.dataset.answer = photo.dataset.saved = found.answer;
        }
        show(photo);
    }

    list.addEventListener('click', event => {
        const photo = event.target.closest('.photo');
        if (!photo) return;
        const isAgain = photo === chosen;
        choose(photo, false);
        if (isAgain) showLarge();
    });
    large.addEventListener('click', closeLarge);
    answers.addEventListener('click', event => {
        const button = event.target.closest('[data-answer]');
        if (!button) return;
        answer(button.dataset.answer);
        button.blur();
    });

    forAll.addEventListener('change', () => {
        setForAll(forAll.checked);
        forAll.blur();
    });

    document.addEventListener('keydown', event => {
        if (event.ctrlKey || event.altKey || event.metaKey || event.target.closest('#Choices')) return;
        const key = event.key.toLowerCase();
        // They do what they do elsewhere on a link or a button chosen by the Tab key
        if ((key === 'enter' || key === ' ') && event.target.closest('a, button:not(#Next)')) return;
        // A key held down would answer photo after photo, or go on page after page
        if (event.repeat && !key.startsWith('arrow')) {
            event.preventDefault();
            return;
        }
        const button = answers.querySelector(`[data-key="${CSS.escape(event.key)}"]`);
        if (button) answer(button.dataset.answer);
        else if (key === '+') setForAll(!forAll.checked);
        else if (key === 'enter') answers.requestSubmit();
        else if (key === ' ') large.classList.contains('d-none') ? showLarge() : closeLarge();
        else if (key === 'escape') closeLarge();
        else if (key === 'arrowleft' || key === 'arrowright') {
            const photos = photosOf();
            const other = photos[photos.indexOf(chosen) + (key === 'arrowleft' ? -1 : 1)];
            if (other) choose(other, true);
        } else return;
        event.preventDefault();
    });

    // Not before every answer is saved
    answers.addEventListener('submit', async event => {
        if (goingOn) return;
        event.preventDefault();
        const next = document.getElementById('Next');
        next.disabled = true;
        while (saving.size > 0) await Promise.all(saving);
        next.disabled = false;
        // One that couldn't be saved is shown once, before it's left behind
        const notSaved = photosOf().filter(photo => photo.dataset.error?.startsWith('Not saved') && !photo.dataset.wasTold);
        if (notSaved.length > 0) {
            notSaved.forEach(photo => photo.dataset.wasTold = 'true');
            choose(notSaved[0], true);
            return;
        }
        goingOn = true;
        answers.submit();
    });
    window.addEventListener('beforeunload', event => {
        if (saving.size > 0) event.preventDefault();
    });

    // A browser asks for a few things at a time only, so the ones waited for leave room for the pictures
    async function loadInTurn(photos) {
        for (let photo = photos.shift(); photo; photo = photos.shift()) await load(photo);
    }

    // The rows of photos fill what the answers leave of the window
    const fillTheWindow = () => document.documentElement.style.setProperty('--answers-height', `${answers.offsetHeight}px`);
    fillTheWindow();
    new ResizeObserver(fillTheWindow).observe(answers);
    // The browser went there before the rows had their height. At once, as the loading page would stop Bootstrap's smooth scrolling.
    if (location.hash === '#Photos') list.scrollIntoView({ behavior: 'instant' });

    choose(photosOf()[0], false);
    const toLoad = photosOf();
    for (let loader = 0; loader < 3; loader++) loadInTurn(toLoad);
})();
