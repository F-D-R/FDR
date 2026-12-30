// What the user says about each photo, by its number: there at once, and saved one after the other. If it can't be saved, the one saved last is back.
// save gives undefined, or why it couldn't be saved. A photo nothing is said about has null.
function MakeKept(starting, save, { changed, failed }) {
    const given = new Map(starting);
    const saved = new Map(given);
    let saving = Promise.resolve();
    let waiting = 0;

    function keep(n, value, ...more) {
        given.set(n, value);
        waiting++;
        saving = saving.then(async () => {
            const error = await save(n, value, ...more);
            waiting--;
            if (error === undefined) saved.set(n, value);
            // A later one shows its own outcome
            if (error === undefined || given.get(n) !== value) return;
            given.set(n, saved.get(n));
            changed(n);
            failed(n, error);
        });
        // After it's in the queue, so whenSaved waits for it too
        changed(n);
    }

    window.addEventListener('beforeunload', event => {
        if (waiting > 0) event.preventDefault();
    });

    return { of: n => given.get(n) ?? null, keep, numbers: () => [...given.keys()], count: () => [...given.values()].filter(value => value).length, whenSaved: () => saving };
}

// Undefined or what the program answers, without an error, or why there's no answer
async function SendToProgram(address, content) {
    try {
        const answer = await fetch(address, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', RequestVerificationToken: document.querySelector('#Changes [name="__RequestVerificationToken"]').value },
            body: JSON.stringify(content)
        });
        return answer.ok ? await answer.json() : { error: 'reload the page.' };
    } catch {
        return { error: "the program isn't running." };
    }
}
