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
