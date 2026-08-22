# Ticketing.MapDefinition

Module định nghĩa sơ đồ chỗ ngồi (seat map) cho venue: section, capacity theo section.

## Kiến trúc

```
Application/Abstractions/   ISeatMapReader — contract đọc section capacity
Infrastructure/Services/    InMemorySeatMapReader — triển khai InMemory từ config
MapDefinitionModuleExtensions.cs
```

## Vai trò & dependency

- Không có upstream dependency.
- Là dependency của **Catalog**: khi tạo `TicketType` loại Reserved Seating (`SeatMapSectionId`), Catalog đọc capacity của section qua `ISeatMapReader` để validate capacity.

## Triển khai hiện tại

- **MVP**: `InMemorySeatMapReader` — đọc capacity từ config section `MapDefinition:SectionCapacities`:

```json
"MapDefinition": {
  "SectionCapacities": {
    "A": 100,
    "B": 80,
    "VIP": 40
  }
}
```

- Khi có schema thật, thay bằng DB-backed reader (cùng interface `ISeatMapReader`).

## Endpoints

Chưa có controller — module chỉ cung cấp contract nội bộ cho các module khác.
