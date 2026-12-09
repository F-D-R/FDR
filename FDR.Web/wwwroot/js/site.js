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
