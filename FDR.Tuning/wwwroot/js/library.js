// Shows how far the run is, and loads the page again at its end, with the new list
const run = document.getElementById("Run");

async function showStatus() {
    try {
        const response = await fetch("?handler=Status", { cache: "no-store" });
        if (!response.ok) throw new Error(response.statusText);
        const status = await response.json();
        if (!status.isRunning) {
            location.reload();
            return;
        }
        const bar = run.querySelector(".progress");
        bar.setAttribute("aria-valuenow", status.percent);
        bar.firstElementChild.style.width = status.percent + "%";
        document.getElementById("Counts").textContent = status.counts;
        document.getElementById("Time").textContent = status.time;
        document.getElementById("RunText").textContent = status.text;
    } catch {
        document.getElementById("RunText").textContent = "The program doesn't answer. If it was closed, start it again: what was read is kept.";
    }
    setTimeout(showStatus, 1000);
}

if (run?.dataset.isRunning === "true") showStatus();
