# Modular Monolith Backend Architecture Specification

## Overview

The ticketing platform backend is built as a **Modular Monolith** using **.NET 9**.
All modules live within a single solution (`Ticketing.sln`) to maintain low operational complexity while enforcing strict structural boundaries between business domains.

The solution consists of three main project categories:
1. **`Ticketing.Core`**: Zero-dependency domain abstractions, numeric business error codes (`int`), `.resx` localization resources, shared primitives (Pagination, Standard API Responses, Exceptions, Utilities & Extensions).
2. **`Ticketing.Infrastructure`**: Cross-cutting technical infrastructure (HttpCurrentUserContext, SystemDateTimeProvider, Outbox pattern, Inbox idempotency, Middlewares, Health checks).
3. **`src/Modules/*`**: Domain modules as independent C# projects (`.csproj`).

---

## Solution & Directory Structure

```text
production/backend/
├── Ticketing.sln                       ← Single solution containing all projects
├── src/
│   ├── Ticketing.Core/                 ← Zero-Dependency Domain Abstractions & Utilities
│   │   ├── Abstractions/               ← ICurrentUserContext, IDateTimeProvider
│   │   ├── Models/                     ← ApiResponse<T>, PagedRequest, PagedResult<T>
│   │   ├── Exceptions/                 ← BaseException, DomainException, NotFoundException, ValidationException
│   │   ├── Resources/                  ← BusinessErrorCodes (int), BusinessErrorMessages.resx
│   │   ├── Utilities/                  ← DateTimeUtils, CryptoUtils
│   │   └── Extensions/                 ← StringExtensions, EnumerableExtensions, DateTimeExtensions
│   │
│   ├── Ticketing.Infrastructure/       ← Cross-Cutting Technical Concerns & Implementations
│   │   ├── Auth/                       ├── HttpCurrentUserContext (Implements ICurrentUserContext via IHttpContextAccessor)
│   │   ├── Services/                   ├── SystemDateTimeProvider (Implements IDateTimeProvider)
│   │   ├── Outbox/                     ├── Outbox pattern repository & metrics
│   │   ├── Inbox/                      ├── Inbox pattern repository for idempotency
│   │   ├── Middleware/                 ├── ProblemDetails, Correlation ID, CSRF
│   │   └── Health/                     └── Postgres readiness check
│   │
│   ├── Ticketing.Api/                  ← Composition Root (Web Host)
│   │   ├── Program.cs                  ← Service registration & middleware pipeline
│   │   ├── OutboxWorker.cs             ← Outbox background worker service
│   │   └── Controllers/                ← Host-level diagnostic & health endpoints
│   │       ├── HealthController.cs
│   │       └── OutboxController.cs
│   │
│   └── Modules/                        ← Domain Modules (Independent .csproj)
│       ├── Ticketing.Identity/         ← User, Session, OIDC, Org authorization
│       ├── Ticketing.Notification/     ← Notification & Email/SMS dispatch module
│       ├── Ticketing.Catalog/          ← Catalog & Event management module
│       ├── Ticketing.MapDefinition/    ← Seat maps & layout definition module
│       ├── Ticketing.Inventory/        ← Real-time ticket inventory module
│       ├── Ticketing.Booking/          ← Reservation & checkout workflow module
│       ├── Ticketing.Payment/          ← Payment integration module
│       ├── Ticketing.Ticketing/        ← Ticket generation & lifecycle module
│       └── Ticketing.Admission/        ← Entry validation & scan module
```

---

## Core Layer Architecture (`Ticketing.Core`)

> [!IMPORTANT]
> **Zero-Dependency Guarantee**: `Ticketing.Core` MUST NOT reference any other project in the solution or any third-party framework packages (such as ASP.NET Core MVC, Entity Framework Core, Npgsql, etc.). It relies strictly on standard C# primitives (`Microsoft.NET.Sdk`).

### Business Error Codes & Localization (`.resx`)

Business error codes are represented as **Numeric `int` Constants** categorized by business domains:

| Numeric Range | Domain Module | Example Error Codes |
|---|---|---|
| `1000 - 1999` | System / Common | `1001` (ValidationError), `1004` (NotFound), `1002` (Unauthorized), `1500` (InternalError) |
| `2000 - 2999` | Identity / Session | `2001` (InvalidToken), `2002` (SessionExpired), `2003` (UserNotFound) |
| `3000 - 3999` | Catalog / Event | `3001` (EventNotFound), `3002` (EventCancelled) |
| `4000 - 4999` | Inventory / Seats | `4001` (SeatAlreadyLocked), `4002` (SeatNotAvailable) |
| `5000 - 5999` | Booking / Order | `5001` (TicketSoldOut), `5002` (HoldExpired) |
| `6000 - 6999` | Payment | `6001` (PaymentGatewayError), `6002` (PaymentDeclined) |
| `7000 - 7999` | Ticketing / Admission| `7001` (TicketAlreadyScanned), `7002` (InvalidQrCode) |
| `8000 - 8999` | Notification | `8001` (EmailSendFailed) |

Every numeric error code maps to a localized message in `BusinessErrorMessages.resx` (with key `ERR_<code_number>`, e.g., `ERR_1001`, `ERR_5001`).

---

## Dependency Graph & Module Rules

```text
               ┌──────────────────────┐
               │    Ticketing.Api     │
               └──────────┬───────────┘
                          │ (References All)
         ┌────────────────┴────────────────┐
         ▼                                 ▼
┌──────────────────┐            ┌──────────────────────┐
│  Domain Modules  │ ─────────► │Ticketing.Infrastructure│
│(Identity, Booking│            └──────────┬───────────┘
│ Notification,...)│                       │
└────────┬─────────┘                       │
         │                                 │
         └────────────────┬────────────────┘
                          ▼
               ┌──────────────────────┐
               │    Ticketing.Core    │  ◄── Zero External/Internal Dependencies
               └──────────────────────┘
```

1. **`Ticketing.Core`** defines numeric business error codes, `.resx` messages, abstractions (`ICurrentUserContext`, `IDateTimeProvider`) and models with ZERO external dependencies.
2. **`Ticketing.Infrastructure`** implements those contracts (`HttpCurrentUserContext` using `IHttpContextAccessor`, `SystemDateTimeProvider`).
3. **Domain Modules** consume the abstractions and throw exceptions using numeric business error codes.
> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
