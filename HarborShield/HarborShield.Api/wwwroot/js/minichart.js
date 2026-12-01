(async () => {
    const host = document.getElementById("mini-chart");
    if (!host) return;
    const track = JSON.parse(host.dataset.track || "[]");
    if (track.length === 0) { host.innerHTML = '<p class="empty">No positions recorded.</p>'; return; }

    const topo = await fetch("/data/land-50m.json").then(r => r.json());
    const land = topojson.feature(topo, topo.objects.land);
    const width = host.clientWidth, height = host.clientHeight;
    const projection = d3.geoMercator().fitExtent([[30, 30], [width - 30, height - 30]], { type: "LineString", coordinates: track.map(p => [p[0], p[1]]) });
    if (projection.scale() > 400000) projection.scale(400000);
    const path = d3.geoPath(projection);

    const svg = d3.select(host).append("svg").attr("viewBox", `0 0 ${width} ${height}`);
    svg.append("path").datum(d3.geoGraticule().step([0.25, 0.25])()).attr("d", path).attr("fill", "none").attr("stroke", "var(--ink)").attr("stroke-opacity", 0.1);
    svg.append("path").datum(land).attr("d", path).attr("fill", "var(--land)").attr("stroke", "var(--land-edge)").attr("stroke-width", 0.6);

    const xy = track.map(p => projection([p[0], p[1]]));
    const speed = d3.scaleLinear().domain([0, d3.max(track, p => p[2]) || 1]).range([1.2, 3.2]);
    for (let i = 1; i < xy.length; i++) {
        const km = d3.geoDistance(track[i - 1], track[i]) * 6371;
        svg.append("line")
            .attr("x1", xy[i - 1][0]).attr("y1", xy[i - 1][1]).attr("x2", xy[i][0]).attr("y2", xy[i][1])
            .attr("stroke", km > 8 ? "var(--magenta)" : "var(--ink)")
            .attr("stroke-dasharray", km > 8 ? "4 3" : null)
            .attr("stroke-width", speed(track[i][2]));
    }
    svg.selectAll("circle").data(xy).join("circle").attr("cx", d => d[0]).attr("cy", d => d[1]).attr("r", 1.6).attr("fill", "var(--ink)");
    const [lx, ly] = xy[xy.length - 1];
    svg.append("circle").attr("cx", lx).attr("cy", ly).attr("r", 5).attr("fill", "none").attr("stroke", "var(--magenta)").attr("stroke-width", 1.5);
})();
