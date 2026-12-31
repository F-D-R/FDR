// The pictures of the eyes, at 100% and at 200%, on the pages that show them

// One of the screen's pixels for each of the photo's, whatever the screen's scaling and the browser's zoom
function ShowEyesInFullSize(list) {
    const show = () => list.style.setProperty('--side', `${list.dataset.side / devicePixelRatio}px`);
    show();
    window.addEventListener('resize', show);
}

// Why a picture can't be shown is the program's answer
function TellWhyNoPicture(eye) {
    const picture = eye.querySelector('.eye-picture img');
    const message = eye.querySelector('.eye-message');
    const tell = async () => {
        try {
            message.textContent = await (await fetch(picture.src)).text();
        } catch {
            message.textContent = "The program isn't running.";
        }
    };
    if (picture.complete && picture.naturalWidth === 0) tell();
    else picture.addEventListener('error', tell);
}
