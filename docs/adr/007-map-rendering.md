# ADR-007: Canvas/Konva cho Map Editor và seat viewer

**Trạng thái:** Proposed

## Context

PoC chứng minh Konva hỗ trợ polygon, anchors, zoom/pan và viewer. Production cần map lớn, accessibility và versioned schema.

## Decision

Dùng canvas scene graph với Konva làm baseline. `map-engine` tách khỏi SPA framework/business booking. Áp dụng layers, LOD/culling và immutable published map version.

## Consequences

- Tương tác/editor hiệu quả và tái sử dụng engine.
- Canvas không tự accessible; cần list/keyboard alternative.
- Cần benchmark seat count/device và memory lifecycle.

## Alternatives

- SVG: semantics tốt nhưng node count lớn có thể chậm; giữ làm fallback cho map nhỏ/export.
- DOM tuyệt đối: rejected cho map phức tạp.
- WebGL custom: chỉ xem xét nếu canvas benchmark không đạt.

## Validation

Datasets 1k/10k/50k seats, mobile/desktop FPS, hit-test latency, memory leaks, accessibility flow và export fidelity.

