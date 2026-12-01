(() => {
    const frame = document.getElementById("chart");
    if (!frame) return;

    const tip = document.getElementById("chart-tip");
    const scaleLabel = document.getElementById("chart-scale");
    const NM_KM = 1.852;
    let landPromise = fetch("/data/land-50m.json").then(r => r.json()).then(t => topojson.feature(t, t.objects.land));

    const svg = d3.select(frame).insert("svg", ":first-child").attr("role", "img").attr("aria-label", "Chart of tracked vessels");
    const defs = svg.append("defs");
    defs.append("pattern").attr("id", "hatch").attr("width", 6).attr("height", 6)
        .attr("patternUnits", "userSpaceOnUse").attr("patternTransform", "rotate(45)")
        .append("line").attr("x1", 0).attr("y1", 0).attr("x2", 0).attr("y2", 6)
        .attr("stroke", "var(--magenta)").attr("stroke-width", 1).attr("stroke-opacity", 0.45);

    const root = svg.append("g");
    const layers = Object.fromEntries(["graticule", "land", "zones", "tracks", "vessels", "labels"].map(n => [n, root.append("g").attr("class", `layer-${n}`)]));

    const zoom = d3.zoom().scaleExtent([0.1, 40]).on("zoom", (event) => {
        root.attr("transform", event.transform);
        layers.vessels.selectAll("path").attr("transform", d => d.transform + ` scale(${1 / event.transform.k})`);
        layers.tracks.selectAll("path").attr("stroke-width", null).style("stroke-width", `${1.2 / event.transform.k}px`);
        updateScale(event.transform.k);
    });
    svg.call(zoom);

    let projection;

    function coreExtent(points) {
        const lons = points.map(p => p[0]).sort(d3.ascending);
        const lats = points.map(p => p[1]).sort(d3.ascending);
        const pad = 1.5;
        return [
            [d3.quantileSorted(lons, 0.025) - pad, d3.quantileSorted(lats, 0.025) - pad],
            [d3.quantileSorted(lons, 0.975) + pad, d3.quantileSorted(lats, 0.975) + pad]
        ];
    }

    function fit(data, width, height) {
        const points = data.vessels.map(v => v.track[v.track.length - 1]);
        const corners = points.length >= 2 ? coreExtent(points) : [[-125, 24], [-66, 49]];
        return d3.geoMercator().fitExtent([[40, 40], [width - 40, height - 40]], { type: "MultiPoint", coordinates: corners });
    }

    function updateScale(k) {
        if (!projection) return;
        const [cx, cy] = [frame.clientWidth / 2, frame.clientHeight / 2];
        const a = projection.invert([cx, cy]);
        const b = projection.invert([cx + 100 / k, cy]);
        const nm = d3.geoDistance(a, b) * 6371.0088 / NM_KM;
        scaleLabel.textContent = `100 px ≈ ${nm >= 10 ? nm.toFixed(0) : nm.toFixed(1)} nm`;
    }

    function shipPath() {
        return "M0,-7 L4,5 L0,3 L-4,5 Z";
    }

    async function render() {
        const data = await fetch(frame.dataset.endpoint, { headers: { Accept: "application/json" } }).then(r => r.json());
        const land = await landPromise;
        const width = frame.clientWidth, height = frame.clientHeight;
        svg.attr("viewBox", `0 0 ${width} ${height}`);

        projection = fit(data, width, height);
        const path = d3.geoPath(projection);

        layers.graticule.selectAll("path").data([d3.geoGraticule().step([1, 1])()]).join("path").attr("class", "graticule").attr("d", path);
        layers.land.selectAll("path").data([land]).join("path").attr("class", "land").attr("d", path);

        layers.zones.selectAll("path").data(data.zones).join("path").attr("class", "zone")
            .attr("d", z => path({ type: "Polygon", coordinates: [z.ring.slice().reverse()] }));
        layers.labels.selectAll("text.zone-label").data(data.zones).join("text").attr("class", "zone-label")
            .attr("x", z => projection(z.ring[3])[0] + 4).attr("y", z => projection(z.ring[3])[1] - 5)
            .text(z => z.name.replace(/\s*\(simulated\).*$/, " (sim.)"));

        const line = d3.line().x(p => projection([p[0], p[1]])[0]).y(p => projection([p[0], p[1]])[1]).curve(d3.curveLinear);
        layers.tracks.selectAll("path").data(data.vessels, v => v.id).join("path")
            .attr("class", v => `track${v.openCaseSeverity ? " flagged" : ""}`)
            .attr("d", v => line(v.track));

        const vessels = data.vessels.map(v => {
            const last = v.track[v.track.length - 1];
            const [x, y] = projection([last[0], last[1]]);
            return { ...v, last, transform: `translate(${x},${y}) rotate(${last[3] || 0})` };
        });

        layers.vessels.selectAll("path").data(vessels, v => v.id).join("path")
            .attr("class", v => `vessel${v.openCaseSeverity ? " flagged" : ""}`)
            .attr("d", shipPath)
            .attr("transform", v => v.transform)
            .on("mouseenter", (event, v) => {
                tip.style.display = "block";
                tip.innerHTML = `${v.name}<br>${v.declaredType ?? "type n/a"} · ${v.last[2].toFixed(1)} kn · ${Math.round(v.last[3])}°` +
                    (v.openCaseSeverity ? `<br><span style="color:var(--magenta)">open notice: ${v.openCaseSeverity}</span>` : "");
                highlight(v.id, true);
            })
            .on("mousemove", (event) => {
                const [mx, my] = d3.pointer(event, frame);
                tip.style.left = `${mx}px`;
                tip.style.top = `${my}px`;
            })
            .on("mouseleave", (event, v) => {
                tip.style.display = "none";
                highlight(v.id, false);
            })
            .on("click", (event, v) => {
                const notice = document.querySelector(`.notice[data-vessel="${v.id}"] a`);
                if (notice) window.location.href = notice.href;
            });

        updateScale(d3.zoomTransform(svg.node()).k);
    }

    function highlight(vesselId, on) {
        document.querySelectorAll(`.notice[data-vessel="${vesselId}"]`).forEach(n => n.classList.toggle("is-highlighted", on));
    }

    document.querySelectorAll(".notice").forEach(n => {
        n.addEventListener("mouseenter", () => layers.vessels.selectAll("path").filter(v => v.id === n.dataset.vessel).style("fill", "var(--amber)"));
        n.addEventListener("mouseleave", () => layers.vessels.selectAll("path").style("fill", null));
    });

    render();
    setInterval(render, 30000);
    window.addEventListener("resize", () => { clearTimeout(window.__hsResize); window.__hsResize = setTimeout(render, 200); });
})();
