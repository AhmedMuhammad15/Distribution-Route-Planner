"use strict";

(() => {
    const byId = id => document.getElementById(id);
    const data = JSON.parse(byId("planner-data").textContent);
    const form = byId("route-form");
    function position(items, value) {
        for (let index = 0; index < items.length; index++)
            if (items[index] === value) return index;
        return -1;
    }

    function keep(items, accepts) {
        const result = [];
        for (const item of items) {
            if (accepts(item)) result[result.length] = item;
        }
        return result;
    }

    // Database identifiers, hub names and location names use the Latin alphabet.
    function searchText(value) {
        const upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        const lower = "abcdefghijklmnopqrstuvwxyz";
        let start = 0, end = value.length;
        while (start < end && value[start] <= " ") start++;
        while (end > start && value[end - 1] <= " ") end--;
        let text = "";
        for (let i = start; i < end; i++) {
            const ch = value[i];
            const index = ch >= "A" && ch <= "Z" ? position(upper, ch) : -1;
            text += index < 0 ? ch : lower[index];
        }
        return text;
    }

    const locations = {};
    for (const location of data.locations) {
        locations["$" + location.id] = location;
        location.searchLabel = searchText(label(location));
    }
    let chosenStops = [];
    for (const id of data.required || [])
        if (position(chosenStops, id) < 0) chosenStops[chosenStops.length] = id;
    const hubBoxes = form.querySelectorAll('input[name="Hubs"]');
    const tripRadios = form.querySelectorAll('input[name="RoundTrip"]');
    const algorithm = byId("algorithm");
    let oneWayAlgorithm = "dijkstra";
    let eligible = [];
    let first = data.start || "";
    let last = data.end || "";
    let ruleRows = [];
    const ruleKinds = [
        ["after", "Any time after"],
        ["next", "Immediately after"],
        ["last", "Visit last"]
    ];

    function markChanged() {
        const note = byId("stale-note");
        if (note) note.hidden = false;
    }

    function isRoundTrip() {
        for (const radio of tripRadios)
            if (radio.checked) return radio.value === "true";
        return false;
    }

    function syncAlgorithmOptions() {
        const dijkstra = algorithm.querySelector('option[value="dijkstra"]');
        if (isRoundTrip() || (isPaired() && (byId("booker-return").checked || byId("supplier-return").checked))) {
            if (dijkstra) {
                oneWayAlgorithm = algorithm.value;
                dijkstra.remove();
            }
            algorithm.value = "floyd";
        } else if (!dijkstra) {
            algorithm.add(new Option("Dijkstra", "dijkstra"), 0);
            algorithm.value = oneWayAlgorithm;
        }
    }

    function label(location) {
        return location.id + " · " + location.name + " · " + location.hub;
    }

    function matches(location, search) {
        const text = location.searchLabel;
        for (let start = 0; start <= text.length - search.length; start++) {
            let offset = 0;
            while (offset < search.length && text[start + offset] === search[offset]) offset++;
            if (offset === search.length) return true;
        }
        return false;
    }

    function fillSelect(select, options, value, emptyLabel) {
        const fragment = document.createDocumentFragment();
        fragment.append(new Option(emptyLabel, ""));
        for (const location of options) fragment.append(new Option(label(location), location.id));
        select.replaceChildren(fragment);
        select.value = value;
        if (select.selectedIndex < 0) select.value = "";
    }

    function renderEndpoints() {
        const round = isRoundTrip();
        const search = searchText(byId("endpoint-search").value);
        const choices = keep(eligible, location => matches(location, search) || location.id === first || location.id === last);
        fillSelect(byId("start"), choices, first, "Choose start");
        fillSelect(byId("end"), choices, round ? first : last, "Choose end");
        byId("end").disabled = round;
        byId("end").required = !round;
        byId("return-note").hidden = !round;
    }

    function serviceLocations() {
        if (byId("mode").value === "all") return eligible;
        const end = isRoundTrip() ? "" : last;
        return keep(eligible, location => location.id === first || location.id === end ||
            position(chosenStops, location.id) >= 0);
    }

    function inputLabel(caption, control) {
        const field = document.createElement("label");
        field.className = "field";
        const title = document.createElement("span");
        title.textContent = caption;
        field.append(title, control);
        return field;
    }

    function addRule(kind = "after", before = "", after = "") {
        const row = document.createElement("div");
        row.className = "rule-row";
        const kindSelect = document.createElement("select");
        kindSelect.name = "RuleKind";
        for (const [value, title] of ruleKinds) kindSelect.add(new Option(title, value));
        kindSelect.value = kind === "last" || kind === "next" ? kind : "after";
        const remove = document.createElement("button");
        remove.type = "button";
        remove.className = "remove-rule text-button";
        remove.textContent = "Remove";
        remove.setAttribute("aria-label", "Remove this visit rule");
        const beforeSelect = document.createElement("select");
        const afterSelect = document.createElement("select");
        beforeSelect.name = "RuleBefore";
        afterSelect.name = "RuleAfter";
        afterSelect.required = true;
        const beforeLabel = inputLabel("Reference stop", beforeSelect);
        const afterLabel = inputLabel("Visit this stop", afterSelect);
        row.append(inputLabel("Visit rule", kindSelect), remove, afterLabel, beforeLabel);
        const item = {row, kindSelect, beforeSelect, afterSelect, beforeLabel};
        ruleRows[ruleRows.length] = item;
        byId("rules").append(row);

        const choices = serviceLocations();
        fillSelect(beforeSelect, choices, before, "Choose stop");
        fillSelect(afterSelect, choices, after, "Choose stop");
        function updateKind() {
            const pinnedLast = kindSelect.value === "last";
            beforeLabel.hidden = pinnedLast;
            beforeSelect.required = !pinnedLast;
            // Retain the field in the form so all three rule arrays stay aligned.
            if (pinnedLast) beforeSelect.value = "";
            else if (beforeSelect.value === "") beforeSelect.value = before || "";
        }
        updateKind();
        kindSelect.addEventListener("change", updateKind);
        remove.addEventListener("click", () => {
            ruleRows = keep(ruleRows, entry => entry !== item);
            row.remove();
            byId("add-rule").focus();
            markChanged();
        });
        return kindSelect;
    }

    function refreshRuleChoices() {
        if (!ruleRows.length) return;
        const choices = serviceLocations();
        for (const rule of ruleRows) {
            fillSelect(rule.beforeSelect, choices, rule.beforeSelect.value, "Choose stop");
            fillSelect(rule.afterSelect, choices, rule.afterSelect.value, "Choose stop");
        }
    }

    function isEndpoint(id) {
        return id === first || (!isRoundTrip() && id === last);
    }

    function renderStopChoices() {
        const search = searchText(byId("stop-search").value);
        const choices = keep(eligible, location => !isEndpoint(location.id) && matches(location, search));
        const list = document.createDocumentFragment();
        const visibleCount = choices.length < 80 ? choices.length : 80;
        for (let i = 0; i < visibleCount; i++) {
            const location = choices[i];
            const choice = document.createElement("label");
            choice.className = "choice";
            const input = document.createElement("input");
            input.type = "checkbox";
            input.value = location.id;
            input.checked = position(chosenStops, location.id) >= 0;
            input.addEventListener("change", () => {
                if (input.checked) chosenStops[chosenStops.length] = location.id;
                else chosenStops = keep(chosenStops, id => id !== location.id);
                renderStopSummary();
                refreshRuleChoices();
            });
            choice.append(input, document.createTextNode(label(location)));
            list.append(choice);
        }
        byId("stop-options").replaceChildren(list);
        byId("matches").textContent = visibleCount < choices.length
            ? "Showing " + visibleCount + " of " + choices.length + " matches. Type to narrow the list."
            : choices.length + (choices.length === 1 ? " match" : " matches");
    }

    function renderStopSummary() {
        const selected = byId("mode").value === "selected";
        byId("stop-field").hidden = !selected;
        byId("all-note").hidden = selected;
        byId("all-note").textContent = "Includes all " + eligible.length + " eligible locations.";
        byId("stop-summary").textContent = chosenStops.length
            ? chosenStops.length + (chosenStops.length === 1 ? " stop selected" : " stops selected") : "Choose stops";
        const chips = document.createDocumentFragment();
        if (selected) {
            for (const id of chosenStops) {
                const field = document.createElement("input");
                field.type = "hidden";
                field.name = "Required";
                field.value = id;
                const remove = document.createElement("button");
                remove.type = "button";
                remove.className = "chip";
                remove.textContent = id + " ×";
                remove.title = label(locations["$" + id]);
                remove.setAttribute("aria-label", "Remove " + remove.title);
                remove.addEventListener("click", () => {
                    chosenStops = keep(chosenStops, stop => stop !== id);
                    renderStopsAndRules();
                    byId("stop-menu").querySelector("summary").focus();
                    markChanged();
                });
                chips.append(field, remove);
            }
        }
        byId("stop-chips").replaceChildren(chips);
    }

    function renderStopsAndRules() {
        chosenStops = keep(chosenStops, id => !isEndpoint(id));
        renderStopChoices();
        renderStopSummary();
        refreshRuleChoices();
    }

    function refreshScope() {
        const hubs = [];
        let summary = "";
        for (const box of hubBoxes) {
            if (!box.checked) continue;
            if (summary.length) summary += ", ";
            summary += box.value;
            hubs[hubs.length] = box.value;
        }
        const kind = byId("kind").value;
        eligible = keep(data.locations, location => (!hubs.length || position(hubs, location.hub) >= 0) &&
            (kind === "mixed" || (kind === "branches" ? location.branch : !location.branch)));
        const available = {};
        for (const location of eligible) available["$" + location.id] = true;
        if (!available["$" + first]) first = "";
        if (!available["$" + last]) last = "";
        chosenStops = keep(chosenStops, id => available["$" + id]);
        byId("hub-summary").textContent = summary || "All hubs";
        renderEndpoints();
        renderStopsAndRules();
    }

    byId("start").addEventListener("change", event => {
        first = event.target.value;
        if (first && first === last) last = "";
        renderEndpoints();
        renderStopsAndRules();
    });
    byId("end").addEventListener("change", event => {
        last = event.target.value;
        renderStopsAndRules();
    });
    for (const radio of tripRadios) radio.addEventListener("change", () => {
        syncTravelers();
        renderEndpoints();
        renderStopsAndRules();
    });
    for (const box of hubBoxes) box.addEventListener("change", refreshScope);
    byId("kind").addEventListener("change", refreshScope);
    byId("mode").addEventListener("change", renderStopsAndRules);
    byId("all-hubs").addEventListener("click", () => {
        for (const box of hubBoxes) box.checked = false;
        byId("hub-menu").open = false;
        byId("hub-menu").querySelector("summary").focus();
        refreshScope();
        markChanged();
    });
    byId("stop-search").addEventListener("input", renderStopChoices);
    byId("endpoint-search").addEventListener("input", renderEndpoints);
    byId("add-rule").addEventListener("click", () => {
        addRule().focus();
        markChanged();
    });

    const menus = form.querySelectorAll("[data-popup]");
    for (const menu of menus) {
        menu.addEventListener("toggle", () => {
            if (!menu.open) return;
            for (const other of menus) if (menu !== other) other.open = false;
            if (menu === byId("stop-menu")) byId("stop-search").focus();
        });
    }
    document.addEventListener("click", event => {
        for (const menu of menus) if (menu.open && !menu.contains(event.target)) menu.open = false;
    });
    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        for (const menu of menus) if (menu.open) {
            menu.open = false;
            menu.querySelector("summary").focus();
        }
    });

    function isPaired() {
        return byId("role").value === "BookerSupplier";
    }

    const inventory = byId("inventory");
    let soloInventory = inventory.value;
    let wasPaired = isPaired();

    function syncTravelers() {
        const paired = isPaired();
        const round = isRoundTrip();
        if (paired && !wasPaired) soloInventory = inventory.value;
        if (paired) inventory.value = "0";
        else if (wasPaired) inventory.value = soloInventory;
        wasPaired = paired;
        inventory.readOnly = paired;
        byId("booker-heading").hidden = !paired;
        byId("booker-inventory-note").hidden = !paired;
        const supplier = byId("supplier-fields");
        supplier.hidden = supplier.disabled = !paired;
        const returns = byId("return-fields");
        returns.hidden = returns.disabled = !paired || round;
        byId("paired-round-note").hidden = !paired || !round;
        syncAlgorithmOptions();
    }

    function bindVehicleRates(prefix, storagePrefix) {
        const vehicle = byId(prefix + "vehicle");
        const efficiency = byId(prefix + "efficiency");
        const price = byId(prefix + "fuel-price");
        const key = () => storagePrefix + vehicle.value;
        function loadRates() {
            let saved = null;
            try { saved = JSON.parse(localStorage.getItem(key())); } catch { /* Storage is optional. */ }
            if (saved && +saved.efficiency > 0 && +saved.price > 0) {
                efficiency.value = saved.efficiency;
                price.value = saved.price;
            } else {
                const index = position(data.vehicles, vehicle.value);
                efficiency.value = data.averages[index] || 40;
                price.value = 280;
            }
        }
        function saveRates() {
            try {
                localStorage.setItem(key(), JSON.stringify({efficiency: efficiency.value, price: price.value}));
            } catch { /* Calculations still work when storage is disabled. */ }
        }
        vehicle.addEventListener("change", loadRates);
        if (data.saveRates && (!prefix || isPaired())) saveRates();
        if (data.loadRates || (data.saveRates && prefix && !isPaired())) {
            const previousEfficiency = efficiency.value, previousPrice = price.value;
            loadRates();
            if ((!prefix || isPaired()) &&
                (previousEfficiency !== efficiency.value || previousPrice !== price.value)) markChanged();
        }
    }

    bindVehicleRates("", "distribution-route.rates.v1.");
    bindVehicleRates("supplier-", "distribution-route.supplier-rates.v1.");
    byId("role").addEventListener("change", syncTravelers);
    byId("booker-return").addEventListener("change", syncAlgorithmOptions);
    byId("supplier-return").addEventListener("change", syncAlgorithmOptions);
    syncTravelers();
    refreshScope();
    const savedRules = data.ruleKind || [];
    for (let i = 0; i < savedRules.length; i++)
        addRule(savedRules[i], data.ruleBefore[i], data.ruleAfter[i]);
    form.addEventListener("change", event => {
        if (event.target.type !== "search") markChanged();
    });
    form.addEventListener("input", event => {
        if (event.target.type === "number") markChanged();
    });
})();
