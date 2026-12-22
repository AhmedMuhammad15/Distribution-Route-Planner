"use strict";

(() => {
    const panel = document.getElementById("route-complexity");
    if (!panel) return;

    const field = document.getElementById("distance-limit");
    const decision = document.getElementById("limit-decision");
    const distance = +panel.dataset.verifiedMetres;
    const lowerBound = +panel.dataset.lowerBound;

    function kmValue(metres) {
        const remainder = metres % 1000;
        const padding = remainder < 10 ? "00" : remainder < 100 ? "0" : "";
        return (metres - remainder) / 1000 + "." + padding + remainder;
    }

    function checkLimit() {
        if (!field.validity.valid) {
            decision.textContent = "Enter a nonnegative distance with up to three decimal places.";
            return;
        }

        // Convert the browser's decimal input to whole metres before comparing.
        const scaled = field.valueAsNumber * 1000;
        if (scaled > 9007199254740991) {
            decision.textContent = "Yes · The verified route fits within this limit.";
            return;
        }
        const fraction = scaled % 1;
        const limit = scaled - fraction + (fraction >= 0.5 ? 1 : 0);
        if (distance <= limit) {
            decision.textContent = "Yes · " + kmValue(distance) + " ≤ " + kmValue(limit) +
                " km · " + kmValue(limit - distance) + " km to spare";
        } else if (limit < lowerBound) {
            const bound = distance === lowerBound ? "the minimum" : "the lower bound";
            decision.textContent = "No · " + kmValue(lowerBound - limit) + " km below " + bound;
        } else {
            decision.textContent = "Undetermined · This route exceeds the limit by " +
                kmValue(distance - limit) + " km. A shorter order may fit.";
        }
    }

    field.addEventListener("input", checkLimit);
    checkLimit();
})();
