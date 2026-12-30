// The page of the questions about the photos to check the model with: one after the other over the larger view, and once all are answered, what the model
// found, beside the answers
(() => {
    const list = document.getElementById('Questions');
    if (!list) return;
    const photos = [...list.querySelectorAll('[data-n]')];
    for (const picture of list.querySelectorAll('img')) picture.addEventListener('error', () => ShowWhyNoPicture(picture));

    const large = document.getElementById('LargePhoto');
    const largePicture = large.querySelector('.large-photo-picture');
    const template = document.getElementById('MarksTemplate').content;
    const questionBar = template.querySelector('.question-bar');
    const resultBar = template.querySelector('.result-bar');
    const closer = template.querySelector('.closer');
    const marks = MakeMarks();
    const finder = MakeFinder(n => photos[n].dataset.findings, n => {
        if (n === shown) show();
    });
    large.querySelector('.modal-content').append(questionBar, marks.bar, resultBar, closer);

    let shown = null;
    let waiting = null;
    // Only of the photo shown, until its place is clicked
    let asksForTheOtherEye = false;
    // The photos' sizes in pixels, as the places clicked are in them
    const sizes = new Map();
    // What was found beside the answers, or the request for it
    const comparisons = new Map();

    const given = MakeKept(JSON.parse(document.getElementById('AnswersOnThem').textContent).map((answers, n) => [n, answers]), save, {
        changed: n => {
            comparisons.delete(n);
            showSign(n);
            showCount();
            if (n !== shown) return;
            // The buttons change, and the keys go to what has the focus
            large.focus();
            tell('');
            show();
            lookAtTheQuestion();
        },
        failed: (n, error) => {
            if (n === shown) tell(`It wasn't saved: ${error}`);
        }
    });

    async function save(n, answers) {
        const { head = null, eye = null, sharpness = null, hasOtherAnimals = null, withoutAnimal = null, otherEye = null, cantTellWhich = false } = answers ?? {};
        return (await SendToProgram('/Questions?handler=Answer', { sample: photos[n].dataset.id, head, eye, sharpness, hasOtherAnimals, withoutAnimal, otherEye, cantTellWhich })).error;
    }

    const placeOf = part => part?.seen === 'Visible' ? part : null;

    // The next one to ask, null if all are answered
    function questionOf(answers) {
        if (answers?.withoutAnimal || answers?.cantTellWhich) return null;
        if (!answers?.head) return 'head';
        if (!answers.eye) return 'eye';
        if (!answers.sharpness && (placeOf(answers.eye) ?? placeOf(answers.head))) return 'sharpness';
        return typeof answers.hasOtherAnimals === 'boolean' ? null : 'others';
    }

    // Answered by a click on the photo
    const isAPlace = question => ['head', 'eye', 'otherEye'].includes(question);

    const askedNow = () => asksForTheOtherEye ? 'otherEye' : questionOf(given.of(shown));

    function tell(text) {
        for (const message of large.querySelectorAll('.question-message')) message.textContent = text;
    }

    function show() {
        const answers = given.of(shown);
        const question = askedNow();
        questionBar.classList.toggle('d-none', question === null);
        for (const bar of [marks.bar, resultBar]) bar.classList.toggle('d-none', question !== null);
        for (const part of questionBar.querySelectorAll('[data-question]')) part.classList.toggle('d-none', part.dataset.question !== question);
        questionBar.querySelector('.back').classList.toggle('d-none', question === 'head');
        for (const name of questionBar.querySelectorAll('.judged-part')) name.textContent = placeOf(answers?.eye) ? 'eye' : 'head';
        for (const button of large.querySelectorAll('.other-eye')) {
            button.classList.toggle('d-none', !placeOf(answers?.eye));
            button.classList.toggle('active', Boolean(answers?.otherEye));
            button.setAttribute('aria-pressed', Boolean(answers?.otherEye));
        }
        largePicture.classList.toggle('is-waiting-for-a-place', isAPlace(question));
        showCloser();

        // Until then nothing covers what is asked about, not even the places clicked
        if (question !== null) {
            marks.clear();
            return;
        }
        const findings = finder.answerOf(shown);
        const found = finder.findingsOf(shown);
        if (found) marks.draw(found, placeOf(answers.head), placeOf(answers.eye), placeOf(answers.otherEye));
        else marks.clear();
        marks.about.classList.toggle('text-warning', findings?.error !== undefined);
        marks.about.textContent = findings?.error ?? findings?.about.join(' · ') ?? 'Looking…';
        showResult(found);
    }

    // To answer it well
    function lookAtTheQuestion() {
        const answers = given.of(shown);
        const question = askedNow();
        const place = question === 'eye' || question === 'otherEye' ? placeOf(answers.head) : question === 'sharpness' ? placeOf(answers.eye) ?? placeOf(answers.head) : null;
        const size = sizes.get(shown);
        if (place && size) largeView.zoomTo(place.x / size.width, place.y / size.height);
        else largeView.showWhole();
    }

    const photoShown = () => largePicture.querySelector('img');
    const isLoaded = photo => photo?.naturalWidth > 0 && !new URL(photo.src).searchParams.has('small');

    // The part whose sharpness is asked, with two of the screen's pixels for each of the photo's, beside the photo itself with one
    function showCloser() {
        const answers = given.of(shown);
        const place = placeOf(answers?.eye) ?? placeOf(answers?.head);
        const photo = photoShown();
        const isAsked = askedNow() === 'sharpness' && place !== null && isLoaded(photo);
        closer.classList.toggle('d-none', !isAsked);
        if (!isAsked) return;
        // Near an edge of the photo the place isn't in the middle
        closer.classList.toggle('is-on-the-left', place.x > photo.naturalWidth / 2);
        const side = Math.round(Math.min(largePicture.clientWidth * 0.4, largePicture.clientHeight * 0.6) * devicePixelRatio);
        closer.width = closer.height = side;
        closer.style.width = closer.style.height = `${side / devicePixelRatio}px`;
        const context = closer.getContext('2d');
        context.imageSmoothingQuality = 'high';
        context.drawImage(photo, place.x - side / 4, place.y - side / 4, side / 2, side / 2, 0, 0, side, side);
    }

    // The photo itself comes after its small copy
    new MutationObserver(() => {
        const photo = photoShown();
        if (shown === null || !isLoaded(photo)) return;
        const isNew = !sizes.has(shown);
        sizes.set(shown, { width: photo.naturalWidth, height: photo.naturalHeight });
        if (isNew) {
            show();
            lookAtTheQuestion();
        } else showCloser();
    }).observe(largePicture, { childList: true });

    function showResult(found) {
        const n = shown;
        const comparison = comparisons.get(n);
        const isThere = comparison && !(comparison instanceof Promise);
        resultBar.querySelector('.result').textContent = isThere ? comparison.about.join(' · ') : '';
        for (const button of resultBar.querySelectorAll('[data-part]')) {
            const isResult = isThere && comparison[button.dataset.part] === button.dataset.result;
            button.classList.toggle('active', isResult);
            button.setAttribute('aria-pressed', isResult);
        }
        for (const [part, canCorrect] of Object.entries({ head: isThere && comparison.canCorrectHead, eye: isThere && comparison.canCorrectEye, others: isThere && comparison.canCorrectOthers }))
            resultBar.querySelector(`[data-correct="${part}"]`).classList.toggle('d-none', !canCorrect);
        // Without a place to start from nothing is found
        if (!found?.found || comparisons.has(n)) return;
        const asked = compare(n, found);
        comparisons.set(n, asked);
        asked.then(answer => {
            // The answers may have changed meanwhile
            if (comparisons.get(n) !== asked) return;
            if (answer.comparison) comparisons.set(n, answer.comparison);
            if (n !== shown) return;
            if (answer.error) tell(`It couldn't be compared: ${answer.error}`);
            else show();
        });
    }

    async function compare(n, findings) {
        await given.whenSaved();
        return SendToProgram('/Questions?handler=Compare', { sample: photos[n].dataset.id, findings });
    }

    async function correct(part, result) {
        const n = shown;
        const { found, others } = finder.findingsOf(n);
        // The word on the other animals is about the boxes
        const about = part === 'others' ? { otherBoxes: others } : {};
        const answer = await SendToProgram('/Questions?handler=Correct', { sample: photos[n].dataset.id, found, [part]: result, ...about });
        comparisons.delete(n);
        if (n !== shown) return;
        if (answer.error) tell(`It wasn't saved: ${answer.error}`);
        show();
    }

    function answer(changes) {
        given.keep(shown, { head: null, eye: null, sharpness: null, hasOtherAnimals: null, withoutAnimal: null, otherEye: null, cantTellWhich: false, ...given.of(shown), ...changes });
    }

    function askForTheOtherEye(asks) {
        asksForTheOtherEye = asks;
        // The buttons change, and the keys go to what has the focus
        large.focus();
        show();
        lookAtTheQuestion();
    }

    // The last answer is taken back, so it's asked again
    function goBack() {
        const answers = given.of(shown);
        if (!answers) return;
        if (asksForTheOtherEye) {
            askForTheOtherEye(false);
            return;
        }
        if (answers.withoutAnimal || answers.cantTellWhich) answer({ withoutAnimal: null, cantTellWhich: false });
        else if (typeof answers.hasOtherAnimals === 'boolean') answer({ hasOtherAnimals: null });
        else if (answers.sharpness) answer({ sharpness: null });
        else if (answers.otherEye) answer({ otherEye: null });
        // The eye of a head that can't be seen wasn't asked
        else if (answers.eye && answers.head.seen === 'Visible') answer({ eye: null });
        else if (answers.head) answer({ head: null, eye: null });
    }

    // All of them, so the photo isn't answered any more. The program drops the user's word on what was found with them.
    function undo() {
        given.keep(shown, null);
    }

    function takes(x, y) {
        const question = askedNow();
        if (!isAPlace(question)) return false;
        const size = sizes.get(shown);
        if (!size) {
            tell('Wait until the photo is there.');
            return true;
        }
        asksForTheOtherEye = false;
        answer({ [question]: { seen: 'Visible', x: Math.round(x * size.width), y: Math.round(y * size.height) } });
        return true;
    }

    // To the next photo, or to the page with the next ones
    const goesOnAs = 'questionsGoOn';
    async function goOn() {
        const next = large.querySelector('.large-photo-step[data-step="1"]');
        if (!next.classList.contains('d-none')) {
            next.click();
            large.focus();
            return;
        }
        if (Number(list.dataset.more) === 0) {
            tell('That was the last one.');
            return;
        }
        await given.whenSaved();
        sessionStorage.setItem(goesOnAs, 'true');
        if (list.dataset.next) location.assign(list.dataset.next);
        else location.reload();
    }

    function press(button) {
        const { answerTo, value } = button.dataset;
        if (answerTo === 'head') answer({ head: { seen: value }, eye: { seen: value } });
        else if (answerTo === 'eye') answer({ eye: { seen: value } });
        else if (answerTo === 'others') answer({ hasOtherAnimals: value === 'true' });
        else if (answerTo === 'cantTellWhich') answer({ cantTellWhich: true });
        else if (answerTo) answer({ [answerTo]: value });
        else if (button.dataset.part) correct(button.dataset.part, button.dataset.result);
        else if (button.classList.contains('back')) goBack();
        else if (button.classList.contains('undo')) undo();
        else if (button.classList.contains('other-eye')) given.of(shown).otherEye ? answer({ otherEye: null }) : askForTheOtherEye(true);
        else if (button.classList.contains('go-on')) goOn();
    }

    for (const bar of [questionBar, resultBar])
        bar.addEventListener('click', event => {
            const button = event.target.closest('button');
            if (button) press(button);
        });

    // Before a button that has the focus gets it
    large.addEventListener('keydown', event => {
        if (event.repeat || event.altKey || event.ctrlKey || event.shiftKey || event.metaKey || shown === null) return;
        const isDone = askedNow() === null;
        const button = [...(isDone ? resultBar : questionBar).querySelectorAll('[data-key]')].find(button => button.dataset.key === event.key.toLowerCase() && button.closest('.d-none') === null);
        if (button) press(button);
        else if (!isDone || !marks.turnByKey(event.key.toLowerCase())) return;
        event.preventDefault();
        event.stopPropagation();
    }, true);

    function showSign(n) {
        const sign = photos[n].querySelector('.answers-sign');
        const answers = given.of(n);
        const isStarted = answers && questionOf(answers) !== 'head';
        const isDone = answers && questionOf(answers) === null;
        sign.className = `answers-sign ${isDone ? 'fa fa-circle-check text-success me-1' : isStarted ? 'fa fa-pen text-primary me-1' : ''}`;
        if (isStarted) sign.title = isDone ? 'All answered' : 'Some answers are missing';
        else sign.removeAttribute('title');
    }

    // The page has only some of the photos, so only what changed on it is counted
    const countOnThePage = () => given.numbers().filter(n => questionOf(given.of(n)) === null).length;
    const atFirst = countOnThePage();

    function showCount() {
        for (const [id, sign] of [['CountAnswered', 1], ['CountNotAnswered', -1]]) {
            const count = document.getElementById(id);
            count.textContent = Number(count.dataset.count) + sign * (countOnThePage() - atFirst);
        }
    }

    for (const n of given.numbers()) showSign(n);

    const largeView = MakePhotosLarge(list, {
        photoOf: n => ({ baseName: photos[n].dataset.name, time: photos[n].dataset.time ?? '', folder: photos[n].dataset.folder ?? '', photo: photos[n].querySelector('.small-photo').href }),
        numbersOf: () => photos.map(photo => Number(photo.dataset.n)),
        over: marks.marks,
        canZoom: true,
        takes,
        showing: (n, ahead) => {
            shown = n;
            asksForTheOtherEye = false;
            tell('');
            show();
            if (sizes.has(n)) lookAtTheQuestion();
            clearTimeout(waiting);
            // Not for each photo of quick steps
            waiting = setTimeout(() => finder.ask([n, ...ahead]), 150);
        },
        closed: last => {
            shown = null;
            clearTimeout(waiting);
            finder.ask([]);
            const link = photos[last].querySelector('.small-photo');
            link.scrollIntoView({ block: 'nearest' });
            return link;
        }
    });

    if (sessionStorage.getItem(goesOnAs) !== null) {
        sessionStorage.removeItem(goesOnAs);
        photos[0]?.querySelector('.small-photo').click();
    }
})();
