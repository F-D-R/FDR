// The page of samples
(() => {
    const list = document.getElementById('Samples');
    if (!list) return;
    const samples = [...list.querySelectorAll('.sample')];

    for (const picture of list.querySelectorAll('img')) {
        if (picture.complete && picture.naturalWidth === 0 && picture.loading !== 'lazy') ShowWhyNoPicture(picture);
        else picture.addEventListener('error', () => ShowWhyNoPicture(picture));
    }

    list.addEventListener('click', async event => {
        const button = event.target.closest('.take-out');
        if (!button) return;
        const sample = button.closest('.sample');
        const error = sample.querySelector('.sample-error');
        button.disabled = true;
        error.textContent = '';
        try {
            const form = new FormData(document.getElementById('Changes'));
            form.set('id', sample.dataset.id);
            const answer = await fetch(`/Photos?handler=${sample.classList.contains('is-taken-out') ? 'PutBack' : 'TakeOut'}`, { method: 'POST', body: form });
            const saved = answer.ok ? await answer.json() : { error: 'It could not be saved: reload the page.' };
            if (saved.error) error.textContent = saved.error;
            else {
                sample.classList.toggle('is-taken-out', saved.isTakenOut);
                button.textContent = saved.isTakenOut ? 'Put back' : 'Take out';
            }
        } catch {
            error.textContent = "The program isn't running";
        }
        button.disabled = false;
    });

    MakePhotosLarge(list, {
        photoOf: n => ({ baseName: samples[n].dataset.name, time: samples[n].dataset.time ?? '', folder: samples[n].dataset.folder ?? '', photo: samples[n].querySelector('.small-photo').href }),
        numbersOf: () => samples.map(sample => Number(sample.dataset.n)),
        closed: shown => {
            const link = samples[shown].querySelector('.small-photo');
            link.scrollIntoView({ block: 'nearest' });
            return link;
        }
    });
})();
