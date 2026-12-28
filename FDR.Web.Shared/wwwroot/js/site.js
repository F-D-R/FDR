// Please see documentation at https://docs.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.


// The command's description at its page's title (_PageTitle), shown while the mouse is over the info icon or while the icon
// has the keyboard's focus. Not the shared popover script, which only some pages have and which takes its content from an
// element: this one takes the description's HTML from the icon's data-bs-content.
document.querySelectorAll('.page-help').forEach(icon => new bootstrap.Popover(icon, {
    trigger: 'hover focus',
    placement: 'bottom',
    html: true,
    container: 'body',
    customClass: 'page-help-popover'
}));

// Enter in a form's field doesn't send the form: a page's form starts a run that changes files, which only its button should
// start, and a popup's field inside it (e.g. the pattern editor's) would start it with the page's values. A field that gives
// Enter a meaning of its own (e.g. Save as's name) handles it first. A button's Enter still clicks it. A form sent with "get" only
// chooses what the page shows, so Enter sends it.
document.addEventListener('keydown', event => {
    const field = event.target;
    if (event.key === 'Enter' && field instanceof HTMLInputElement && field.form && field.form.getAttribute('method') !== 'get' && !['submit', 'button', 'reset', 'image'].includes(field.type))
        event.preventDefault();
});

// A resize configuration's fields (_ResizeConfigFields), on the Resize page or in the Import page's popup, inside fields
function SetUpResizeFields(fields) {
    const sharpening = fields.querySelector('.resize-sharpening');
    const sigma = fields.querySelector('.resize-sigma');
    const clearMetadata = fields.querySelector('.resize-clear-metadata');
    const handling = fields.querySelector('.resize-color-profile');

    // The sigma is used only by the Gaussian sharpening, so without it the field is hidden, its label too, and disabled, so it
    // isn't sent (the run gets the default sigma then, which it doesn't use, and a leftover invalid one can't stop it)
    function sharpeningChanged() {
        const unused = sharpening.value != sharpening.dataset.gaussian;
        fields.querySelectorAll('.sharpening-sigma').forEach(element => element.classList.toggle('d-none', unused));
        sigma.disabled = unused;
    }

    // With the metadata cleared, the color profile is always converted (see ColorProfileHandling), so the field shows it and
    // can't be changed; unticking the box gives back the choice it had. A disabled field isn't sent, which is fine, as the run
    // converts anyway.
    let handlingChosen = null;
    function clearMetadataChanged() {
        if (clearMetadata.checked) {
            if (!handling.disabled) handlingChosen = handling.value;
            handling.value = handling.dataset.converted;
            handling.disabled = true;
        } else {
            if (handlingChosen !== null) handling.value = handlingChosen;
            handling.disabled = false;
        }
    }

    sharpening.addEventListener('change', sharpeningChanged);
    clearMetadata.addEventListener('change', clearMetadataChanged);
    sharpeningChanged();
    clearMetadataChanged();
}

// In place of a picture that can't be shown, why, which the web tells only when it's asked for it as a text
async function ShowWhyNoPicture(picture) {
    const text = document.createElement('div');
    text.className = 'small text-secondary text-center text-break p-2';
    picture.replaceWith(text);
    try {
        const answer = await fetch(picture.src);
        text.textContent = answer.ok ? "It can't be shown" : await answer.text();
    } catch {
        text.textContent = "The program isn't running";
    }
}

// A table whose rows move up or down by their grip (.row-grip, see site.css): dragged with the pointer, a row moves as the
// pointer passes the middle of another row; with its grip focused, the arrow keys move it by one. The moves are followed on the
// whole page, as moving the row in the page takes the pointer from its grip. shownRowsOf gives the rows it moves among (not the
// ones hidden as deleted), and moved is called after each move.
function MakeRowsMovable(table, shownRowsOf, moved) {
    let moving = null;
    table.addEventListener('pointerdown', event => {
        const grip = event.target.closest('.row-grip');
        if (!grip || event.button !== 0) return;
        event.preventDefault();
        bootstrap.Tooltip.getInstance(grip)?.hide();
        moving = { row: grip.closest('tr'), pointer: event.pointerId };
        moving.row.classList.add('row-dragging');
        document.body.classList.add('rows-moving');
    });
    table.addEventListener('keydown', event => {
        const grip = event.target.closest('.row-grip');
        if (!grip || (event.key !== 'ArrowUp' && event.key !== 'ArrowDown')) return;
        event.preventDefault();
        const row = grip.closest('tr');
        const shown = shownRowsOf();
        const other = shown[shown.indexOf(row) + (event.key === 'ArrowUp' ? -1 : 1)];
        if (!other) return;
        bootstrap.Tooltip.getInstance(grip)?.hide();
        if (event.key === 'ArrowUp') other.before(row);
        else other.after(row);
        // Moved, it lost the focus
        grip.focus();
        moved();
    });
    document.addEventListener('pointermove', event => {
        if (!moving || event.pointerId !== moving.pointer) return;
        const row = moving.row;
        const shown = shownRowsOf();
        const others = shown.filter(other => other !== row);
        const before = others.find(other => {
            const box = other.getBoundingClientRect();
            return event.clientY < box.top + box.height / 2;
        });
        if (before === shown[shown.indexOf(row) + 1]) return;
        if (before) before.before(row);
        else others[others.length - 1].after(row);
    });
    function stopMoving(event) {
        if (!moving || event.pointerId !== moving.pointer) return;
        moving.row.classList.remove('row-dragging');
        document.body.classList.remove('rows-moving');
        moving = null;
        moved();
    }
    document.addEventListener('pointerup', stopMoving);
    document.addEventListener('pointercancel', stopMoving);
}
