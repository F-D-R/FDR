// The page of the library's photos, with what was found in each drawn over the larger view, and the user's feedback on it
(() => {
    const list = document.getElementById('LibraryPhotos');
    if (!list) return;
    for (const field of document.querySelectorAll('[data-bs-toggle="tooltip"]')) new bootstrap.Tooltip(field);
    const photos = [...list.querySelectorAll('[data-n]')];
    for (const picture of list.querySelectorAll('img')) picture.addEventListener('error', () => ShowWhyNoPicture(picture));

    const large = document.getElementById('LargePhoto');
    const largePicture = large.querySelector('.large-photo-picture');
    const template = document.getElementById('MarksTemplate').content;
    const marks = template.querySelector('.marks');
    const bar = template.querySelector('.marks-bar');
    const about = bar.querySelector('.marks-about');
    // Not there without a work folder
    const feedbackBar = template.querySelector('.feedback-bar');
    const message = feedbackBar?.querySelector('.feedback-message');
    large.querySelector('.modal-content').append(...[bar, feedbackBar].filter(element => element !== null));

    // The marks that are turned off stay so on the next photos, and the next time
    const savedAs = 'marksTurnedOff';
    const turnedOff = new Set((localStorage.getItem(savedAs) ?? '').split(' ').filter(mark => mark !== ''));

    // What was found in each photo, or the request for it
    const found = new Map();
    const asked = new Map();
    let shown = null;
    let waiting = null;

    // Each photo's feedback as it's shown, and as it was saved last. Of one that isn't in them it's null.
    const given = new Map(JSON.parse(document.getElementById('FeedbackOnThem').textContent).map((feedback, n) => [n, feedback]));
    const saved = new Map(given);
    let saving = Promise.resolve();
    let waitingToBeSaved = 0;
    // The part whose place the next click on the photo gives, 'head' or 'eye', the answer on it, and the button that asked for it
    let wanted = null;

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

    // Where the user clicked
    function givenPlaceOf(part) {
        const place = given.get(shown)?.[part];
        return typeof place?.x === 'number' ? place : null;
    }

    function draw(findings) {
        const { width, height, focus, found, measured, others } = findings;
        const crossSize = Math.max(width, height) * 0.015;
        const [inner, length] = [crossSize * 0.4, crossSize * 0.6];
        marks.setAttribute('viewBox', `0 0 ${width} ${height}`);
        const groups = [groupOf('focus', focus.map(boxOf)), groupOf('others', others.map(boxOf))];
        if (found) {
            const { head, eyes } = found;
            // Of the head's area
            const radius = head.size / Math.sqrt(Math.PI);
            groups.push(
                groupOf('head', [shapeOf('circle', { cx: head.x, cy: head.y, r: radius }, !head.isClear)]),
                // The first one's lines start at the square that's measured
                groupOf('eye', eyes.map((eye, n) => n > 0 ? crossOf(eye, inner, length, true) : crossOf(eye, measured.width / 2, length))),
                groupOf('measured', [boxOf(measured)]));
            const givenHead = givenPlaceOf('head');
            const givenEye = givenPlaceOf('eye');
            if (givenHead) groups.push(groupOf('head', [shapeOf('circle', { cx: givenHead.x, cy: givenHead.y, r: radius }, false)], true));
            if (givenEye) groups.push(groupOf('eye', [crossOf(givenEye, inner, length)], true));
        }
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
        showFeedback();
    }

    // The place is on the right one then
    const isOfTheWrongAnimal = part => part?.answer === 'WrongAnimal';

    // Whether all that was found is right
    const isAllRight = feedback => !feedback.withoutAnimal && feedback.head?.answer === 'Right' && feedback.eye?.answer === 'Right' && feedback.hasOtherAnimals === feedback.found.othersSeen;

    function showSign(n) {
        const sign = photos[n].querySelector('.feedback-sign');
        const feedback = given.get(n);
        const nameOf = { Right: 'right', Wrong: 'wrong', NotVisible: 'not visible', NotSure: 'not sure', Person: 'no animal, a person', Neither: 'neither an animal nor a person' };
        sign.className = 'feedback-sign';
        if (!feedback) {
            sign.removeAttribute('title');
            return;
        }
        sign.classList.add('fa', 'me-1', ...isAllRight(feedback) ? ['fa-circle-check', 'text-success'] : ['fa-comment', 'text-primary']);
        sign.title = `Your feedback: ${[
            nameOf[feedback.withoutAnimal],
            feedback.head && (isOfTheWrongAnimal(feedback.head) ? 'wrong animal' : `head ${nameOf[feedback.head.answer]}`),
            feedback.eye && !isOfTheWrongAnimal(feedback.eye) && `eye ${nameOf[feedback.eye.answer]}`,
            feedback.hasOtherAnimals !== null && feedback.hasOtherAnimals !== undefined && (feedback.hasOtherAnimals ? 'there are other animals' : 'no other animals')
        ].filter(text => text).join(', ')}`;
    }

    function showFeedback() {
        if (!feedbackBar) return;
        const found = findingsOf(shown)?.found;
        const feedback = given.get(shown);
        const press = (button, isPressed) => {
            button.disabled = !found;
            button.classList.toggle('active', isPressed);
            button.setAttribute('aria-pressed', isPressed);
        };
        for (const button of feedbackBar.querySelectorAll('[data-part]')) press(button, feedback?.[button.dataset.part]?.answer === button.dataset.answer);
        for (const button of feedbackBar.querySelectorAll('[data-others]')) press(button, String(feedback?.hasOtherAnimals) === button.dataset.others);
        for (const button of feedbackBar.querySelectorAll('[data-without-animal]')) press(button, feedback?.withoutAnimal === button.dataset.withoutAnimal);
        press(feedbackBar.querySelector('[data-wrong-animal]'), isOfTheWrongAnimal(feedback?.head));
        press(feedbackBar.querySelector('[data-middle]'), feedback?.eye?.answer !== 'Wrong' && givenPlaceOf('eye') !== null);
        const allRight = feedbackBar.querySelector('[data-all-right]');
        press(allRight, !!feedback && isAllRight(feedback));
        // Whether there's one that can be seen has to be said
        allRight.disabled = !found?.head.isClear;
        allRight.title = found && !found.head.isClear ? "The head isn't clear for the model: say whether it's at the right place, not visible, or whether there's no animal" : `The head and the eye are right, and there ${found?.othersSeen ? 'are other animals' : 'is no other animal'} (R)`;
        feedbackBar.querySelector('[data-take-back]').classList.toggle('d-none', !feedback);
    }

    const findingsOf = n => found.get(n)?.error === undefined ? found.get(n) : undefined;

    function tell(text, isError = false) {
        if (!message) return;
        message.textContent = text;
        message.classList.toggle('text-warning', isError);
    }

    function setWanted(value) {
        wanted?.button.classList.remove('is-wanted');
        wanted = value;
        wanted?.button.classList.add('is-wanted');
        largePicture.classList.toggle('is-waiting-for-a-place', wanted !== null);
    }

    function stopWanting() {
        setWanted(null);
        tell('');
    }

    // The next click on the photo gives the part's place
    function want(part, answer = 'Wrong') {
        const findings = findingsOf(shown);
        // Then the eye is the right one's too
        if (part === 'eye' && isOfTheWrongAnimal(given.get(shown)?.head)) answer = 'WrongAnimal';
        const buttons = { Right: '[data-middle]', Wrong: `[data-part="${part}"][data-answer="Wrong"]`, WrongAnimal: '[data-wrong-animal]' };
        const animal = answer === 'WrongAnimal' ? ' of the right animal' : '';
        setWanted({ part, answer, button: feedbackBar.querySelector(buttons[answer]) });
        if (part === 'head') {
            tell(`Click the middle of the head${animal} on the photo${answer === 'Wrong' ? ', or press Esc if you can\'t tell where it is' : ' (Esc: stop)'}`);
            // It may be anywhere on it
            if (answer === 'WrongAnimal') largeView.showWhole();
            return;
        }
        const isAnswered = given.get(shown)?.eye?.answer === 'Wrong';
        const otherwise = answer === 'Right' ? '' : isAnswered ? ', or press Esc if you can\'t tell where it is' : answer === 'Wrong' ? ', or only choose an answer for it' : ', or choose "Not visible" or "Not sure"';
        tell(`Click the middle of the eye${animal} on the photo${otherwise} (drag: move the photo${isAnswered ? '' : ', Esc: stop'})`);
        if (largeView.isZoomed()) return;
        const { x, y } = answer === 'Right' ? findings.found.eyes[0] : givenPlaceOf('head') ?? findings.found.head;
        largeView.zoomTo(x / findings.width, y / findings.height);
    }

    // Whether the edge of an eye with its middle there can be in the square that's measured: at the user's right ones the middle was at most 15% of the
    // head's size away
    const isAtTheEyeFound = ({ x, y }, { found, measured }) => Math.hypot(x - found.eyes[0].x, y - found.eyes[0].y) <= measured.width / 2 + found.head.size * 0.15;

    function takes(x, y) {
        const findings = findingsOf(shown);
        if (wanted === null || !findings) return false;
        const { part } = wanted;
        const place = { x: Math.round(x * findings.width), y: Math.round(y * findings.height) };
        const isElsewhere = wanted.answer === 'Right' && !isAtTheEyeFound(place, findings);
        const answer = isElsewhere ? 'Wrong' : wanted.answer;
        keep({ [part]: { answer, ...place } });
        // The eye is mostly wrong too then
        if (part === 'head' && !given.get(shown)?.eye) {
            want('eye');
            return true;
        }
        stopWanting();
        tell(`${isElsewhere ? 'The cross isn\'t on this eye, so it\'s taken as "Wrong". ' : ''}To correct ${isElsewhere ? 'the place' : 'it'}, choose ${part === 'eye' ? '"Middle" (M)' : answer === 'WrongAnimal' ? '"Wrong animal" again' : '"Wrong" again'}`);
        return true;
    }

    // Shown at once, and saved one after the other: the first one of a photo takes a while, as its copy is made
    function keep(changes) {
        const n = shown;
        const { found } = findingsOf(n);
        // Without an animal there's nothing else to say
        let { head = null, eye = null, hasOtherAnimals = null, withoutAnimal = null } = changes.withoutAnimal ? changes : { ...given.get(n), withoutAnimal: null, ...changes };
        // It's about another animal's eye now
        if (isOfTheWrongAnimal(head) !== isOfTheWrongAnimal(given.get(n)?.head) && !('eye' in changes)) eye = null;
        // Then it's the right animal after all
        if (isOfTheWrongAnimal(head) && eye?.answer === 'Right') head = null;
        const feedback = head || eye || hasOtherAnimals !== null || withoutAnimal ? { head, eye, hasOtherAnimals, withoutAnimal, found } : null;
        given.set(n, feedback);
        show();
        showCount();
        showSign(n);
        waitingToBeSaved++;
        saving = saving.then(async () => {
            const error = await save(n, feedback, found);
            waitingToBeSaved--;
            if (error === undefined) saved.set(n, feedback);
            // A later one shows its own outcome
            if (error === undefined || given.get(n) !== feedback) return;
            given.set(n, saved.get(n));
            showCount();
            showSign(n);
            if (n !== shown) return;
            stopWanting();
            show();
            tell(`It wasn't saved: ${error}`, true);
        });
    }

    window.addEventListener('beforeunload', event => {
        if (waitingToBeSaved > 0) event.preventDefault();
    });

    // Undefined, or why it couldn't be
    async function save(n, feedback, found) {
        const { id, file } = photos[n].dataset;
        try {
            const answer = await fetch('/LibraryPhotos?handler=Feedback', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json', RequestVerificationToken: document.querySelector('#Changes [name="__RequestVerificationToken"]').value },
                body: JSON.stringify({ id: Number(id), name: file, head: feedback?.head, eye: feedback?.eye, hasOtherAnimals: feedback?.hasOtherAnimals, withoutAnimal: feedback?.withoutAnimal, found })
            });
            return answer.ok ? (await answer.json()).error : 'reload the page.';
        } catch {
            return "the program isn't running.";
        }
    }

    // The page has only some of the photos, so only what changed on it is counted
    const count = document.getElementById('FeedbackCount');
    const countOnThePage = () => [...given.values()].filter(feedback => feedback).length;
    const countElsewhere = Number(count?.textContent) - countOnThePage();

    function showCount() {
        count.textContent = countElsewhere + countOnThePage();
    }

    // With the middle, if the user clicked it already on this animal
    function withPlace(part, answer) {
        const before = given.get(shown)?.[part];
        const place = givenPlaceOf(part);
        return place && !isOfTheWrongAnimal(before) ? { answer, x: place.x, y: place.y } : { answer };
    }

    function sayAllRight() {
        stopWanting();
        keep({ head: withPlace('head', 'Right'), eye: withPlace('eye', 'Right'), hasOtherAnimals: findingsOf(shown).found.othersSeen });
    }

    function answer(part, value) {
        const before = given.get(shown)?.[part];
        // The click is only needed if the middle isn't known yet, or to correct it
        if (value === 'Wrong' && (before?.answer !== 'Right' || givenPlaceOf(part) === null)) {
            // It stays without the place if the user can't tell where it is. For the wrong animal it asks for the right one's eye.
            if (before?.answer !== 'Wrong' && !(part === 'eye' && isOfTheWrongAnimal(given.get(shown)?.head))) keep({ [part]: { answer: value } });
            want(part);
            return;
        }
        stopWanting();
        // The eye of a head that can't be seen can't be either
        keep({ [part]: value === 'Right' || value === 'Wrong' ? withPlace(part, value) : { answer: value }, ...part === 'head' && value === 'NotVisible' ? { eye: { answer: value } } : {} });
    }

    feedbackBar?.addEventListener('click', event => {
        const button = event.target.closest('button');
        if (!button) return;
        if (button.dataset.part) answer(button.dataset.part, button.dataset.answer);
        else if (button.dataset.others) {
            stopWanting();
            keep({ hasOtherAnimals: button.dataset.others === 'true' });
        } else if (button.dataset.withoutAnimal) {
            stopWanting();
            keep({ withoutAnimal: button.dataset.withoutAnimal });
        } else if ('allRight' in button.dataset) sayAllRight();
        else if ('wrongAnimal' in button.dataset) want('head', 'WrongAnimal');
        // After "Wrong" the middle was clicked already, so this corrects it
        else if ('middle' in button.dataset) want('eye', given.get(shown)?.eye?.answer === 'Wrong' ? 'Wrong' : 'Right');
        else {
            stopWanting();
            // The button goes, and the keys go to what has the focus
            large.focus();
            keep({ head: null, eye: null, hasOtherAnimals: null });
        }
    });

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
        const key = event.key.toLowerCase();
        const mark = { f: 'focus', h: 'head', e: 'eye', o: 'others' }[key];
        if (event.repeat || event.altKey || event.ctrlKey || event.shiftKey || event.metaKey) return;
        const button = [...feedbackBar?.querySelectorAll('[data-key]') ?? []].find(button => button.dataset.key === key);
        if (mark) turn(mark);
        else if (button?.disabled === false) button.click();
        // Why "All right" can't be chosen
        else if (button && findingsOf(shown)?.found) tell(button.title, true);
        else return;
        event.preventDefault();
    });
    // Before the window's own, which would close it
    large.addEventListener('keydown', event => {
        if (event.key !== 'Escape' || wanted === null) return;
        event.stopImmediatePropagation();
        stopWanting();
    }, true);
    for (const button of bar.querySelectorAll('[data-mark]')) button.addEventListener('click', () => turn(button.dataset.mark));
    showTurnedOn();
    for (const n of given.keys()) showSign(n);

    const largeView = MakePhotosLarge(list, {
        photoOf: n => ({ baseName: photos[n].dataset.name, time: photos[n].dataset.time ?? '', folder: photos[n].dataset.folder ?? '', photo: photos[n].querySelector('.small-photo').href }),
        numbersOf: () => photos.map(photo => Number(photo.dataset.n)),
        over: marks,
        canZoom: true,
        takes,
        showing: (n, ahead) => {
            shown = n;
            stopWanting();
            show();
            clearTimeout(waiting);
            // Not for each photo of quick steps
            waiting = setTimeout(() => ask([n, ...ahead]), 150);
        },
        closed: last => {
            stopWanting();
            shown = null;
            clearTimeout(waiting);
            ask([]);
            const link = photos[last].querySelector('.small-photo');
            link.scrollIntoView({ block: 'nearest' });
            return link;
        }
    });
})();
