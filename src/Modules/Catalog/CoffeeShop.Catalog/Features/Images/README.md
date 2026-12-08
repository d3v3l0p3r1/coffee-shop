---
tags:
  - type/feature
  - module/catalog
  - status/final
  - phase/mvp
aliases:
  - Menu images
---

# Catalog · Images

Menu item photos (task [[docs/plan/tasks/T16-catalog-module|T16]]). Part of [[src/Modules/Catalog/README|Catalog]].

| File | Role |
|---|---|
| `MenuImages.cs` | `MenuImageProcessor`: JPEG/PNG/WebP ≤ 5 MB, upright by EXIF rotation, WebP (quality 80) with the longer side at most 800 px and 200 px, never enlarged. File name = first 16 hex of the SHA-256 of the upload. SkiaSharp (MIT) with `SkiaSharp.NativeAssets.Linux.NoDependencies`. |
| `MenuImageStore.cs` | `IMenuImageStore`: `BlobMenuImageStore` (container `menu-images`, `DefaultAzureCredential`, `Storage:BlobEndpoint`) or `FileMenuImageStore` (`Storage:LocalPath`, development and tests; refused in Production) |
| `MenuImageEndpoints.cs` | `POST /api/catalog/admin/items/{id}/image` (Manager, multipart `file`, 5 MB body limit) → `{ url, thumbnailUrl }`; `GET /api/catalog/images/{storeId}/{itemId}/{hash}[-200].webp` (anonymous, `Cache-Control: public, max-age=31536000, immutable`) |

Paths: `menu-images/{storeId}/{itemId}/{hash}.webp` and `{hash}-200.webp`. A new upload gets new names, so cached URLs never go stale; the old files stay (a few KB each). The image is not part of `MenuItemChanged`; the menu cache is invalidated on upload.
