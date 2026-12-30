// The Results page: the AI model looks at the photos it hasn't seen yet, a few at a time, then the page is loaded again
(async () => {
    const place = document.getElementById('Looking');
    if (!place) return;
    const all = Number(place.dataset.all);
    const atFirst = Number(place.dataset.missing);
    let missing = atFirst;
    while (missing > 0) {
        place.textContent = `The model is looking at the photos: ${all - missing} of ${all} done …`;
        const answer = await SendToProgram('/Results?handler=Look', {});
        if (answer.error) {
            place.classList.add('text-danger');
            place.textContent = `${missing} of ${all} photos aren't in the results: ${answer.error}`;
            if (missing < atFirst) place.insertAdjacentHTML('beforeend', ' <a class="text-decoration-none" href="/Results">Show the ones done meanwhile</a>');
            return;
        }
        missing = answer.missing;
    }
    location.reload();
})();
