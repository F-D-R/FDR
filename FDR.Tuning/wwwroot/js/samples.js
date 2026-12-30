// The Samples page
(() => {
    // The kinds of animals without photos are shown on a click
    const showAll = document.getElementById('ShowAllKinds');
    showAll?.addEventListener('click', () => {
        for (const row of document.querySelectorAll('#Kinds .is-without-photos')) row.classList.remove('d-none');
        showAll.remove();
    });

    // The photos to check the model with are taken a few at a time, as each is read from the library
    const part = document.getElementById('ForChecking');
    if (!part) return;
    const choose = part.querySelector('.choose');
    const stop = part.querySelector('.stop');
    const message = part.querySelector('.message');
    let isStopped = false;

    function tell(text, isError = false) {
        message.textContent = text;
        message.classList.toggle('text-danger', isError);
    }

    async function takeMore() {
        try {
            const answer = await fetch('/?handler=TakeForChecking', { method: 'POST', body: new FormData(document.getElementById('Changes')) });
            return answer.ok ? await answer.json() : { error: 'reload the page.' };
        } catch {
            return { error: "the program isn't running." };
        }
    }

    choose.addEventListener('click', async () => {
        choose.disabled = true;
        stop.disabled = false;
        stop.classList.remove('d-none');
        isStopped = false;
        tell('Choosing the photos and copying them from the library …');
        let more;
        do {
            more = await takeMore();
            if (more.error === undefined) tell(`${more.photos} chosen, ${more.missing} to go …`);
        } while (more.error === undefined && more.taken > 0 && more.missing > 0 && !isStopped);
        if (more.error === undefined) {
            location.reload();
            return;
        }
        stop.classList.add('d-none');
        choose.disabled = false;
        tell(`Not all could be taken: ${more.error}`, true);
    });

    stop.addEventListener('click', () => {
        isStopped = true;
        stop.disabled = true;
    });
})();
