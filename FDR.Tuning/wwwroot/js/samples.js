// The Samples page: the kinds of animals without photos are shown on a click
(() => {
    const button = document.getElementById('ShowAllKinds');
    if (!button) return;
    button.addEventListener('click', () => {
        for (const row of document.querySelectorAll('#Kinds .is-without-photos')) row.classList.remove('d-none');
        button.remove();
    });
})();
