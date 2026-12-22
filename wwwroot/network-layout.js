"use strict";

// One turn runs around the circle. Reduce it to the first quadrant before
// evaluating the sine series. The layout only needs drawing precision.
function networkSine(turn) {
    turn %= 1;
    if (turn < 0) turn += 1;
    if (turn > 0.5) return -networkSine(turn - 0.5);
    if (turn > 0.25) turn = 0.5 - turn;
    const radians = turn * 6.283185307179586;
    const square = radians * radians;
    return radians * (1 + square * (-1 / 6 + square * (1 / 120 +
        square * (-1 / 5040 + square * (1 / 362880 - square / 39916800)))));
}

window.layoutDistributionNetwork = function layoutDistributionNetwork(nodeCount, edges) {
    if (nodeCount === 0) return [];
    if (nodeCount === 1) return [{ x: 0, y: 0 }];

    const neighbors = [];
    for (let i = 0; i < nodeCount; i++) neighbors[i] = [];
    for (const edge of edges) {
        neighbors[edge.from][neighbors[edge.from].length] = edge.to;
        neighbors[edge.to][neighbors[edge.to].length] = edge.from;
    }

    const parent = [], order = [];
    function rootAt(root) {
        let count = 1;
        order[0] = root;
        parent[root] = -1;
        for (let i = 0; i < count; i++) {
            const node = order[i];
            for (const child of neighbors[node]) {
                if (child === parent[node]) continue;
                parent[child] = node;
                order[count++] = child;
            }
        }
    }

    // Anchor the drawing at the centroid of the tree. Removing this node
    // leaves the smallest possible largest branch, independent of trip start.
    rootAt(0);
    const size = [];
    let center = 0, bestBalance = nodeCount;
    for (let i = nodeCount - 1; i >= 0; i--) {
        const node = order[i];
        size[node] = 1;
        let largest = 0;
        for (const child of neighbors[node]) {
            if (child === parent[node]) continue;
            size[node] += size[child];
            if (size[child] > largest) largest = size[child];
        }
        const remainder = nodeCount - size[node];
        if (remainder > largest) largest = remainder;
        if (largest < bestBalance || (largest === bestBalance && node < center)) {
            center = node;
            bestBalance = largest;
        }
    }

    rootAt(center);
    const leaves = [];
    for (let i = nodeCount - 1; i >= 0; i--) {
        const node = order[i];
        let count = 0;
        for (const child of neighbors[node])
            if (child !== parent[node]) count += leaves[child];
        leaves[node] = count || 1;
    }

    // Leaf counts allocate proportional sectors around the center. Each branch
    // uses its sector as a guide while fanning its own children apart locally.
    const firstLeaf = [], angle = [];
    firstLeaf[center] = 0;
    for (let i = 0; i < nodeCount; i++) {
        const node = order[i];
        let first = firstLeaf[node];
        for (const child of neighbors[node]) {
            if (child === parent[node]) continue;
            firstLeaf[child] = first;
            angle[child] = (first + leaves[child] / 2) / leaves[center];
            first += leaves[child];
        }
    }

    const positions = [];
    positions[center] = { x: 0, y: 0 };


    // Reserve a small patch of drawing space for each node. A packed fork can
    // otherwise place unrelated leaves on top of one another.
    const occupied = {};
    occupied["0,0"] = true;
    const spacing = 12;
    function latticeIndex(value) {
        const shifted = value / spacing + (value < 0 ? -0.5 : 0.5);
        return shifted - shifted % 1;
    }
    function place(x, y) {
        const cx = latticeIndex(x), cy = latticeIndex(y);
        let gx = cx, gy = cy;
        for (let radius = 1; occupied[gx + "," + gy]; radius++) {
            let nearest = Infinity;
            for (let dx = -radius; dx <= radius; dx++) {
                for (let dy = -radius; dy <= radius; dy++) {
                    if (dx !== -radius && dx !== radius && dy !== -radius && dy !== radius) continue;
                    const ix = cx + dx, iy = cy + dy;
                    if (occupied[ix + "," + iy]) continue;
                    const ex = ix * spacing - x, ey = iy * spacing - y;
                    const error = ex * ex + ey * ey;
                    if (error < nearest) {
                        nearest = error;
                        gx = ix;
                        gy = iy;
                    }
                }
            }
        }
        occupied[gx + "," + gy] = true;
        return {x: gx * spacing, y: gy * spacing};
    }

    const heading = [];
    heading[center] = 0;
    for (let i = 1; i < nodeCount; i++) {
        const node = order[i], up = parent[node];
        const fraction = (firstLeaf[node] - firstLeaf[up] + leaves[node] / 2) / leaves[up];
        const guide = angle[node] - angle[order[1]] + 0.04;
        let turn;
        if (up === center) turn = guide;
        else {
            // Small side branches open away from the continuing stem. Gently
            // steer them toward their global sector on subsequent steps.
            turn = heading[up] + (fraction - 0.5) * 0.53;
            let difference = (guide - turn) % 1;
            if (difference < -0.5) difference++;
            if (difference > 0.5) difference--;
            turn += difference * 0.13;
        }
        if (neighbors[up].length < 8) turn += 0.013 * networkSine(node / 8);
        heading[node] = turn;
        const degree = neighbors[up].length;
        // High-degree centers need enough circumference to separate their spokes.
        const length = degree > 8 ? degree * 4 : 40;
        positions[node] = place(
            positions[up].x + length * networkSine(turn + 0.25),
            positions[up].y + length * networkSine(turn)
        );
    }
    // Use the longer dimension for the width of the landscape graph panel.
    let left = 0, right = 0, top = 0, bottom = 0;
    for (const point of positions) {
        if (point.x < left) left = point.x;
        if (point.x > right) right = point.x;
        if (point.y < top) top = point.y;
        if (point.y > bottom) bottom = point.y;
    }
    if (bottom - top > right - left) {
        for (const point of positions) {
            const x = point.x;
            point.x = point.y;
            point.y = -x;
        }
    }
    return positions;
};
