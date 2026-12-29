// The Settings page
(() => {
    const form = document.getElementById('TuningSettings');
    if (!form) return;
    const buttons = document.getElementById('SettingsButtons');
    const saved = JSON.stringify(JSON.parse(form.dataset.saved));
    const input = form.elements['WorkFolder'];
    const place = form.querySelector('.folder-place');
    let leaving = false;

    // As the page model writes the file's (SettingsModel.ValuesOf)
    const values = () => JSON.stringify(Object.fromEntries(['WorkFolder', 'AnimalKeyword', 'PeopleKeyword'].map(name => [name, form.elements[name].value.trim()])));

    const isChanged = () => values() !== saved;

    const refresh = () => buttons.classList.toggle('invisible', !isChanged());

    function ask(folder) {
        return fetch(`/Settings?handler=WorkFolder&folder=${encodeURIComponent(folder)}`)
            .then(response => response.ok ? response.json() : null)
            .catch(() => null);
    }

    // The folder on this computer, under its field: only the last answer, as an earlier one can come later. An empty field is told
    // only at the save.
    let asked = 0;
    async function showPlace() {
        const folder = input.value.trim();
        const mine = ++asked;
        const found = folder ? await ask(folder) : null;
        if (mine !== asked) return;
        const path = found?.path && found.path !== folder ? `On this computer: ${found.path}` : null;
        place.textContent = found?.error ?? [path, found?.note].filter(Boolean).join('. ');
        place.classList.toggle('text-danger', !!found?.error);
        place.classList.toggle('d-none', !place.textContent);
        input.classList.toggle('is-invalid', !!found?.error);
    }

    let timer = 0;
    form.addEventListener('input', event => {
        refresh();
        if (event.target !== input) return;
        clearTimeout(timer);
        timer = setTimeout(showPlace, 300);
    });

    // The selector starts at the field's folder on this computer. Bootstrap closes it before its Select fills its own field, so
    // that's looked at afterwards.
    const picked = document.getElementById('PickedFolder');
    const popup = document.getElementById('PickedFolderFolderPopup');
    let selected = false;
    form.querySelector('.folder-select').addEventListener('click', async () => {
        const folder = input.value.trim();
        const found = folder ? await ask(folder) : null;
        picked.value = found?.path ?? folder;
        selected = false;
        PickedFolderSelectFolderClick();
        bootstrap.Modal.getOrCreateInstance(popup).show();
    });
    document.getElementById('PickedFolderSaveFolder').addEventListener('click', () => selected = true);
    popup.addEventListener('hidden.bs.modal', () => setTimeout(async () => {
        if (!selected || !picked.value) return;
        const folder = picked.value;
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

    // After a refused save the field keeps its error, which only a save may find
    if (!input.classList.contains('is-invalid')) showPlace();
    refresh();
})();
