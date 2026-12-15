const search = document.querySelector("input");
const statusFilter = document.querySelector("select");
const events = document.querySelectorAll(".event");
const normalize = value => value.toLowerCase().normalize("NFD").replace(/\p{M}/gu, "").replaceAll("đ", "d");
function filterEvents() {
    const term = normalize(search.value.trim());
    let count = 0;
    for (const event of events) {
        event.hidden = (statusFilter.value !== "" && event.dataset.status !== statusFilter.value)
            || !normalize(event.textContent).includes(term);
        if (!event.hidden) count++;
    }
    document.querySelector("output").textContent = count + " sự kiện";
}
search.addEventListener("input", filterEvents);
statusFilter.addEventListener("change", filterEvents);
filterEvents();
