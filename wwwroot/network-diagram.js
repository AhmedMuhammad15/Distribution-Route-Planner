"use strict";

(() => {
    const byId = id => document.getElementById(id);
    const source = byId("network-data");
    if (!source) return;
    const network = JSON.parse(source.textContent);
    const {nodes, edges, routePaths, routeSegmentMetres, serviceOrder, returnPath} = network;
    const points = window.layoutDistributionNetwork(nodes.length, edges);
    const svg = byId("network-svg");
    const detail = byId("network-detail");
    const picker = byId("network-location");
    const panel = byId("network-panel");
    const dialog = byId("network-dialog");
    const start = serviceOrder[0];
    const end = serviceOrder[serviceOrder.length - 1];
    const onRoute = [], served = [];
    const world = element("g"), tree = element("g"), routes = element("g");
    const places = element("g"), activePlaces = element("g");
    const contextLabels = element("g"), routeLabels = element("g"), endpointLabels = element("g");
    const captions = [], labelPriority = [[], [], []];
    const ring = element("circle", {class: "nd-ring", visibility: "hidden"});
    let selected = -1, routeOnly = false;
    let baseScale = 1, zoom = 1, centreX = 0, centreY = 0;
    let width = 0, height = 0, drag = null, dragged = false, nativeRequested = false;
    let labelScale = 0, labelScope = false, routeNodes = 0;

    function element(tag, attrs) {
        const node = document.createElementNS("http://www.w3.org/2000/svg", tag);
        for (const key in attrs) node.setAttribute(key, attrs[key]);
        return node;
    }

    function km(metres) {
        const rest = metres % 1000;
        return (metres - rest) / 1000 + "." + (rest < 10 ? "00" : rest < 100 ? "0" : "") + rest + " km";
    }

    function title(node, text) {
        const hint = element("title");
        hint.textContent = text;
        node.append(hint);
    }

    function addLine(group, from, to, metres, style, caption) {
        const a = points[from], b = points[to];
        const line = element("line", {x1:a.x, y1:a.y, x2:b.x, y2:b.y, class:"nd-edge " + style});
        const description = caption + " · " + nodes[from].id + (style === "nd-tree" ? " ↔ " : " → ") + nodes[to].id + " · " + km(metres);
        title(line, description);
        line.addEventListener("click", () => { if (!dragged) detail.textContent = description; });
        group.append(line);
    }

    function addPath(path, weights, style, caption) {
        for (let i = 0; i < path.length; i++) {
            onRoute[path[i]] = true;
            if (i > 0) addLine(routes, path[i - 1], path[i], weights[i - 1], style, caption);
        }
    }

    for (const edge of edges) {
        addLine(tree, edge.from, edge.to, edge.metres, "nd-tree", "Network link");
    }
    // A wider, dashed return stays visible on both sides of a coincident outbound segment.
    addPath(returnPath, network.returnSegmentMetres, "nd-return", network.returnTravelers + " return");
    for (let i = 0; i < routePaths.length; i++)
        addPath(routePaths[i], routeSegmentMetres[i], "nd-route", "Route leg " + (i + 1));
    for (const index of serviceOrder) served[index] = onRoute[index] = true;

    function tripRole(i) {
        if (i === start && i === end) return serviceOrder.length === 1 ? "Start" : "Start and return";
        if (i === start) return "Start";
        if (i === end) return "End";
        if (served[i]) return "Service stop";
        return onRoute[i] ? "In transit" : "";
    }

    for (let i = 0; i < nodes.length; i++) {
        const n = nodes[i], p = points[i];
        let style = "nd-dot " + (n.isBranch ? "nd-branch" : "nd-customer");
        if (onRoute[i]) style += " nd-on-route";
        if (served[i]) style += " nd-service";
        if (i === start || i === end) style += " nd-endpoint";
        const dot = element("circle", {cx:p.x, cy:p.y, class:style, "data-node":i});
        title(dot, n.id + " · " + n.name + " · " + n.hub);
        dot.addEventListener("click", () => { if (!dragged) selectLocation(i, baseScale * zoom < .7); });
        (onRoute[i] ? activePlaces : places).append(dot);
        if (onRoute[i]) routeNodes++;

        const endpoint = i === start || i === end;
        const caption = element("text", {class: "nd-node-label", "data-node-label":i, "data-location-id":n.id});
        if (endpoint) {
            const role = start === end && serviceOrder.length > 1 ? "Start/return" : tripRole(i);
            caption.append(document.createTextNode(role + " "));
        }
        const id = element("tspan", {class:"nd-label-id"});
        id.textContent = n.id;
        caption.append(id);
        (endpoint ? endpointLabels : onRoute[i] ? routeLabels : contextLabels).append(caption);
        const priority = labelPriority[endpoint ? 0 : onRoute[i] ? 1 : 2];
        priority[priority.length] = i;
        captions[i] = caption;
    }
    world.append(tree, places, routes, activePlaces, contextLabels, routeLabels, endpointLabels, ring);
    svg.append(world);

    function selectLocation(index, centre) {
        if (selected >= 0) captions[selected].classList.remove("nd-inspected");
        selected = index;
        if (index >= 0) captions[index].classList.add("nd-inspected");
        picker.value = index < 0 ? "" : "" + index;
        ring.setAttribute("visibility", index < 0 ? "hidden" : "visible");
        if (index < 0) {
            detail.textContent = "Choose a dot or a location to inspect.";
        } else {
            const n = nodes[index], p = points[index], role = tripRole(index);
            detail.textContent = n.id + " · " + n.name + " · " + n.hub + " · " +
                (n.isBranch ? "Branch" : "Customer") + (role ? " · " + role : "");
            ring.setAttribute("cx", p.x);
            ring.setAttribute("cy", p.y);
            if (centre) {
                // The location picker also opens a legible view of a dense neighborhood.
                const readingZoom = 1.5 / baseScale;
                if (zoom < readingZoom) zoom = readingZoom > 64 ? 64 : readingZoom;
                centreX = p.x; centreY = p.y;
            }
        }
        updateView();
    }

    function setChoices() {
        const fragment = document.createDocumentFragment();
        fragment.append(new Option("Choose a location", ""));
        for (let i = 0; i < nodes.length; i++) {
            if (routeOnly && !onRoute[i]) continue;
            fragment.append(new Option(nodes[i].id + " · " + nodes[i].name, i));
        }
        picker.replaceChildren(fragment);
        picker.value = selected < 0 ? "" : "" + selected;
    }

    function fit() {
        width = svg.clientWidth; height = svg.clientHeight;
        if (width <= 0 || height <= 0) return;
        let left = Infinity, right = -Infinity, top = Infinity, bottom = -Infinity;
        for (let i = 0; i < points.length; i++) {
            if (routeOnly && !onRoute[i]) continue;
            const p = points[i];
            if (p.x < left) left = p.x;
            if (p.x > right) right = p.x;
            if (p.y < top) top = p.y;
            if (p.y > bottom) bottom = p.y;
        }
        const xScale = (width - 52) / (right === left ? 30 : right - left);
        const yScale = (height - 50) / (bottom === top ? 30 : bottom - top);
        baseScale = xScale < yScale ? xScale : yScale;
        zoom = 1; centreX = (left + right) / 2; centreY = (top + bottom) / 2;
        updateView();
    }

    function placeLabels(scale, shiftX, shiftY) {
        const count = routeOnly ? routeNodes : nodes.length;
        const defaultSize = count <= 18 ? 11 : 18 * scale;
        const font = defaultSize > 11 ? 11 : defaultSize;
        world.style.setProperty("--label-font", font / scale + "px");
        const point = font < 5 ? 1.1 : font * .24;
        const branch = font < 5 ? 2.2 : font * .4;
        const service = font < 5 ? 2 : font * .34;
        const emphasis = font < 9 ? 9 : font;
        for (const [name, size] of [["--point", point], ["--branch", branch], ["--service", service], ["--terminal", 5.1]])
            world.style.setProperty(name, (size / scale) + "px");
        ring.setAttribute("r", 7.5 / scale);

        // Reserve occupied cells for dots, then place each ID in the least crowded
        // nearby positions. Endpoints choose first. Labels carry a higher collision
        // penalty than dots because even partial text overlaps obscure an ID.
        const occupied = {}, cellSize = font < 1 ? .4 : font * .4;
        function cell(position) {
            const scaled = position / cellSize;
            return scaled - scaled % 1 - (scaled % 1 < 0 ? 1 : 0);
        }
        function footprint(left, top, right, bottom, weight) {
            const firstX = cell(left), lastX = cell(right), lastY = cell(bottom);
            let cost = 0;
            for (let y = cell(top); y <= lastY; y++) {
                let row = occupied[y];
                if (!row && weight) row = occupied[y] = {};
                if (!row) continue;
                for (let x = firstX; x <= lastX; x++) {
                    const prior = row[x] || 0;
                    if (weight) row[x] = prior + weight;
                    cost += prior;
                }
            }
            return cost;
        }
        const radii = [];
        for (let i = 0; i < nodes.length; i++) {
            if (routeOnly && !onRoute[i]) continue;
            const radius = i === start || i === end ? 5.1 : served[i] ? service : nodes[i].isBranch ? branch : point;
            radii[i] = radius;
            const x = points[i].x * scale, y = points[i].y * scale;
            footprint(x - radius, y - radius, x + radius, y + radius, 1);
        }
        for (const group of labelPriority) {
            for (const i of group) {
                if (routeOnly && !onRoute[i]) continue;
                const text = captions[i], anchor = points[i];
                const x = anchor.x * scale, y = anchor.y * scale;
                const emphasize = i === start || i === end || (onRoute[i] && routeNodes <= 8);
                const size = emphasize ? emphasis : font;
                if (emphasize) text.style.fontSize = size / scale + "px";
                const gap = radii[i] + size * .15;
                const w = text.textContent.length * size * 0.64, h = size * 1.18;
                const right = x + gap, left = x - gap - w, middle = x - w / 2;
                const above = y - gap - h, below = y + gap, level = y - h / 2;
                const candidates = [[right, above], [left, above], [right, below], [left, below],
                    [middle, above], [middle, below], [right, level], [left, level],
                    [right, above - h], [left, above - h], [right, below + h], [left, below + h],
                    [middle, above - h], [middle, below + h]];
                let best = candidates[0], bestCost = Infinity;
                for (const box of candidates) {
                    const bx = box[0], by = box[1];
                    let cost = footprint(bx, by, bx + w, by + h, 0);
                    // In the fitted view, keep even the outside labels inside the drawing.
                    if (zoom === 1 && (bx + shiftX < 2 || bx + w + shiftX > width - 2 ||
                        by + shiftY < 2 || by + h + shiftY > height - 2)) cost += 100000;
                    if (cost < bestCost) { best = box; bestCost = cost; }
                    if (cost === 0) break;
                }
                footprint(best[0], best[1], best[0] + w, best[1] + h, 10);
                text.setAttribute("x", best[0] / scale);
                text.setAttribute("y", (best[1] + .9 * size) / scale);
            }
        }
    }

    function updateView() {
        if (!width || !height) return;
        const scale = baseScale * zoom;
        const tx = width / 2 - centreX * scale, ty = height / 2 - centreY * scale;
        world.setAttribute("transform", "translate(" + tx + " " + ty + ") scale(" + scale + ")");
        // Panning moves the entire world together and preserves every text node.
        if (labelScale !== scale || labelScope !== routeOnly) {
            placeLabels(scale, tx, ty);
            labelScale = scale; labelScope = routeOnly;
        }
        byId("network-zoom-in").disabled = zoom >= 64;
        byId("network-zoom-out").disabled = zoom <= 0.5;
    }

    function showRouteOnly(value) {
        if (value === routeOnly) return;
        routeOnly = value;
        tree.style.display = places.style.display = contextLabels.style.display = value ? "none" : "";
        byId("network-context-key").hidden = value;
        byId("network-route").setAttribute("aria-pressed", value);
        byId("network-all").setAttribute("aria-pressed", !value);
        if (selected >= 0 && value && !onRoute[selected]) selectLocation(-1, false);
        setChoices();
        fit();
    }

    function magnify(factor, x = width / 2, y = height / 2) {
        let next = zoom * factor;
        if (next < .5) next = .5;
        if (next > 64) next = 64;
        const offset = 1 / (baseScale * zoom) - 1 / (baseScale * next);
        centreX += (x - width / 2) * offset;
        centreY += (y - height / 2) * offset;
        zoom = next;
        updateView();
    }

    byId("network-all").addEventListener("click", () => showRouteOnly(false));
    byId("network-route").addEventListener("click", () => showRouteOnly(true));
    byId("network-zoom-in").addEventListener("click", () => magnify(1.6));
    byId("network-zoom-out").addEventListener("click", () => magnify(1 / 1.6));
    byId("network-fit").addEventListener("click", fit);
    picker.addEventListener("change", () => selectLocation(picker.value === "" ? -1 : +picker.value, true));
    svg.addEventListener("wheel", e => {
        if (!e.ctrlKey && !dialog.open) return;
        e.preventDefault();
        const rect = svg.getBoundingClientRect();
        magnify(e.deltaY < 0 ? 1.22 : 1 / 1.22, e.clientX - rect.left, e.clientY - rect.top);
    }, {passive:false});
    svg.addEventListener("keydown", e => {
        const step = 32 / (baseScale * zoom);
        switch (e.key) {
            case "+": case "=": magnify(1.6); break;
            case "-": magnify(1 / 1.6); break;
            case "0": fit(); break;
            case "ArrowLeft": centreX -= step; break;
            case "ArrowRight": centreX += step; break;
            case "ArrowUp": centreY -= step; break;
            case "ArrowDown": centreY += step; break;
            default: return;
        }
        e.preventDefault();
        updateView();
    });
    svg.addEventListener("pointerdown", e => {
        if (e.button !== 0 || drag !== null) return;
        dragged = false;
        drag = {id:e.pointerId, x:e.clientX, y:e.clientY, centreX, centreY};
    });
    svg.addEventListener("pointermove", e => {
        if (!drag || drag.id !== e.pointerId) return;
        const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
        if (!dragged && dx * dx + dy * dy < 16) return;
        if (!dragged) svg.setPointerCapture(e.pointerId);
        dragged = true;
        centreX = drag.centreX - dx / (baseScale * zoom);
        centreY = drag.centreY - dy / (baseScale * zoom);
        updateView();
    });
    function endDrag(e) { if (drag && drag.id === e.pointerId) drag = null; }
    window.addEventListener("pointerup", endDrag);
    svg.addEventListener("pointercancel", endDrag);
    svg.addEventListener("lostpointercapture", endDrag);

    const full = byId("network-full"), close = byId("network-close");
    full.addEventListener("click", () => {
        dialog.showModal();
        dialog.append(panel);
        close.focus();
        fit();
        if (document.fullscreenEnabled && !document.fullscreenElement) {
            nativeRequested = true;
            document.documentElement.requestFullscreen().catch(() => { nativeRequested = false; });
        }
    });
    close.addEventListener("click", () => dialog.close());
    document.addEventListener("fullscreenchange", () => {
        if (nativeRequested && !document.fullscreenElement && dialog.open) dialog.close();
    });
    dialog.addEventListener("close", () => {
        if (nativeRequested && document.fullscreenElement) document.exitFullscreen().catch(() => {});
        nativeRequested = false;
        byId("network-home").append(panel);
        fit();
        full.focus();
    });

    panel.hidden = full.hidden = false;
    setChoices();
    selectLocation(-1, false);
    fit();
    new ResizeObserver(() => {
        if (width !== svg.clientWidth || height !== svg.clientHeight) fit();
    }).observe(svg);
})();
