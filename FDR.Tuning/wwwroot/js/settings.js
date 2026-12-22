// The Settings page
(() => {
    const form = document.getElementById('TuningSettings');
    if (!form) return;
    const list = document.getElementById('SampleFolders');
    const buttons = document.getElementById('SettingsButtons');
    const saved = JSON.stringify(JSON.parse(form.dataset.saved));
    const rows = () => [...list.querySelectorAll('.sample-folder')];
    const inputOf = field => field.querySelector('input');
    let leaving = false;
    let added = 0;

    // As the page model writes the file's (SettingsModel.ValuesOf)
    function values() {
        return JSON.stringify({
            WorkFolder: form.elements['WorkFolder'].value.trim(),
            SampleFolders: rows().map(row => ({
                Folder: inputOf(row.querySelector('.folder-field')).value.trim(),
                Categories: [...row.querySelectorAll('.btn-check:checked')].map(box => box.value)
            }))
        });
    }

    const isChanged = () => values() !== saved;

    function refresh() {
        buttons.classList.toggle('invisible', !isChanged());
        document.getElementById('NoSampleFolders').classList.toggle('d-none', rows().length > 0);
        document.getElementById('SampleFoldersTitles').classList.toggle('d-md-flex', rows().length > 0);
    }

    function ask(field, folder) {
        return fetch(`/Settings?handler=${field.dataset.handler}&folder=${encodeURIComponent(folder)}`)
            .then(response => response.ok ? response.json() : null)
            .catch(() => null);
    }

    // The folder on this computer, under its field: only the last answer, as an earlier one can come later. An empty field is told
    // only at the save.
    async function showPlace(field) {
        const input = inputOf(field);
        const folder = input.value.trim();
        const asked = field.dataset.asked = Number(field.dataset.asked ?? 0) + 1;
        const found = folder ? await ask(field, folder) : null;
        if (asked !== Number(field.dataset.asked)) return;
        const place = field.querySelector('.folder-place');
        const path = found?.path && found.path !== folder ? `On this computer: ${found.path}` : null;
        place.textContent = found?.error ?? [path, found?.note].filter(Boolean).join('. ');
        place.classList.toggle('text-danger', !!found?.error);
        place.classList.toggle('d-none', !place.textContent);
        input.classList.toggle('is-invalid', !!found?.error);
    }

    // A refused save's error can be about two folders, e.g. the work folder in a sample folder, so changing one can solve the
    // other's
    function showErrorsAgain(changed) {
        form.querySelectorAll('.folder-field').forEach(field => {
            if (field !== changed && inputOf(field).classList.contains('is-invalid')) showPlace(field);
        });
    }

    const timers = new WeakMap();
    form.addEventListener('input', event => {
        const field = event.target.closest('.folder-field');
        if (field) {
            clearTimeout(timers.get(field));
            timers.set(field, setTimeout(() => {
                showPlace(field);
                showErrorsAgain(field);
            }, 300));
        }
        refresh();
    });

    document.getElementById('AddSampleFolder').addEventListener('click', () => {
        list.insertAdjacentHTML('beforeend', document.getElementById('SampleFolderTemplate').innerHTML.replaceAll('NEW', `new${++added}`));
        refresh();
        inputOf(rows().at(-1).querySelector('.folder-field')).focus();
    });

    // The selector starts at the field's folder on this computer. Bootstrap closes it before its Select fills its own field, so
    // that's looked at afterwards.
    const picked = document.getElementById('PickedFolder');
    const popup = document.getElementById('PickedFolderFolderPopup');
    let picking = null;
    let selected = false;
    form.addEventListener('click', async event => {
        const button = event.target.closest('button');
        if (button?.classList.contains('sample-folder-remove')) {
            button.closest('.sample-folder').remove();
            showErrorsAgain(null);
            refresh();
        }
        if (!button?.classList.contains('folder-select')) return;
        picking = button.closest('.folder-field');
        const folder = inputOf(picking).value.trim();
        const found = folder ? await ask(picking, folder) : null;
        picked.value = found?.path ?? folder;
        selected = false;
        PickedFolderSelectFolderClick();
        bootstrap.Modal.getOrCreateInstance(popup).show();
    });
    document.getElementById('PickedFolderSaveFolder').addEventListener('click', () => selected = true);
    popup.addEventListener('hidden.bs.modal', () => setTimeout(async () => {
        const field = picking;
        picking = null;
        if (!selected || !field || !picked.value) return;
        const folder = picked.value;
        const input = inputOf(field);
        input.value = await fetch(`/Settings?handler=Picked&folder=${encodeURIComponent(folder)}&before=${encodeURIComponent(input.value)}`)
            .then(response => response.ok ? response.text() : folder)
            .catch(() => folder);
        input.dispatchEvent(new Event('input', { bubbles: true }));
    }));

    form.addEventListener('submit', () => leaving = true);
    document.getElementById('SettingsCancel').addEventListener('click', () => {
        leaving = true;
        location.replace('/Settings');
    });
    window.addEventListener('beforeunload', event => {
        if (!leaving && isChanged()) event.preventDefault();
    });

    // A reload would send the save again
    history.replaceState(null, '', location.href);

    // After a refused save the fields keep its errors, some of which only a save finds
    form.querySelectorAll('.folder-field').forEach(field => {
        if (!inputOf(field).classList.contains('is-invalid')) showPlace(field);
    });
    refresh();
})();
