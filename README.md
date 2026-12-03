# TecnoMarket API

API ASP.NET Core para productos, promociones y pedidos. Las imágenes del catálogo están incluidas en `wwwroot/images/products` y se sirven desde este backend en `/images/products/{archivo}`.

## Publicar en Render

1. Publica este proyecto como servicio **Web** con runtime **Docker** y usa el `Dockerfile` de esta carpeta.
2. Configura `FIRESTORE_SYNC_ENABLED=false` para mantener Firebase desactivado.
3. Render proporciona `RENDER_EXTERNAL_HOSTNAME` automáticamente. La API lo usa para devolver las URL públicas de las imágenes. Si necesitas fijar el dominio manualmente, configura `PUBLIC_API_URL`, por ejemplo `https://tecnomarket-vy27.onrender.com`.

El sitio estático del frontend debe tener la variable de compilación `API_BASE_URL` configurada con la URL HTTPS de esta API. Esto se configura en Render y no requiere modificar el código del frontend.

Con Firestore desactivado, los pedidos y cambios de inventario se guardan en memoria y se pierden cuando el servicio reinicia.
