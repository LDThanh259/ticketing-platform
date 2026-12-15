"""Deterministic show layouts. Synthetic seats are always review-only."""
from math import ceil, sqrt
from uuid import NAMESPACE_URL, uuid5


def uid(kind, key):
    return str(uuid5(NAMESPACE_URL, f"ticketbox.vn/{kind}/{key}"))


def layout(event, show, mode):
    sections = []
    y = 100
    for index, ticket in enumerate(show["tickets"]):
        key = ticket["ticketSourceKey"]
        capacity = ticket["capacity"]
        seated = mode == "mappedSeat"
        section_id = uid("section", key)
        rows = []
        if seated:
            if capacity > 4000:
                raise ValueError("seat_grid_requires_review")
            columns = min(20, ceil(sqrt(capacity * 1.6)))
            for n, start in enumerate(range(0, capacity, columns)):
                count = min(columns, capacity - start)
                seats = [dict(id=uid("seat", f"{key}/{start+j}"), seatNumber=j+1,
                              positionX=320 + (j-(count-1)/2)*24, positionY=y+30+n*26, isActive=True)
                         for j in range(count)]
                rows.append(dict(id=uid("row", f"{key}/{n}"), rowLabel=f"R{n+1}",
                                 seatCount=count, seats=seats))
        bottom = y + (60 + len(rows)*26 if seated else 110)
        sections.append(dict(id=section_id, name=ticket["name"], type=int(seated),
                             points=[40,y,600,y,600,bottom,40,bottom],
                             color=("#2563eb", "#0d9488", "#9333ea", "#ea580c")[index % 4],
                             gaCapacity=None if seated else capacity,
                             seatCount=capacity if seated else 0, rows=rows))
        if mode == "mappedGA":
            ticket.update(salesMode="Mapped", seatMapSectionId=section_id)
        y = bottom + 24
    return dict(eventSourceId=event["sourceId"], eventClientId=event["clientId"],
                showSourceKey=show["sourceKey"], showClientId=show["clientId"],
                mapVersionClientId=uid("map", show["sourceKey"]), mapRequest=dict(sections=sections))
