using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

public class Producto
{
    public int Id { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Categoria { get; set; } = "";
    public string Marca { get; set; } = "";
    public string Modelo { get; set; } = "";
    public string Garantia { get; set; } = "";
    public decimal Precio { get; set; }
    public int Stock { get; set; }
    public decimal Descuento { get; set; }
    public string Imagen { get; set; } = "";
    public string Descripcion { get; set; } = "";
}

public class Promocion
{
    public int Id { get; set; }
    public string Titulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public decimal DescuentoPorcentaje { get; set; }
    public bool Activa { get; set; } = true;
}

public class ItemPedidoRequest
{
    public int ProductoId { get; set; }
    public int Cantidad { get; set; }
}

public class CrearPedidoRequest
{
    public string Cliente { get; set; } = "";
    public string Documento { get; set; } = "";
    public string MetodoPago { get; set; } = "Yape / Plin";
    public List<ItemPedidoRequest> Items { get; set; } = new();
}

public class DetallePedido
{
    public int ProductoId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public int Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal DescuentoPorcentaje { get; set; }
    public decimal Subtotal { get; set; }
}

public class Pedido
{
    public int Id { get; set; }
    public string CodigoSeguimiento { get; set; } = "";
    public string Cliente { get; set; } = "";
    public string Documento { get; set; } = "";
    public string MetodoPago { get; set; } = "";
    public decimal Subtotal { get; set; }
    public decimal Igv { get; set; }
    public decimal Total { get; set; }
    public string Fecha { get; set; } = "";
    public string Estado { get; set; } = "Pendiente";
    public List<DetallePedido> Items { get; set; } = new();
}

public class ActualizarEstadoRequest
{
    public string Estado { get; set; } = "";
}

// Cliente ligero hacia Firebase Cloud Firestore REST API (sin dependencias extra)
public class FirestoreSyncService
{
    private readonly HttpClient _http = new();
    private readonly string _baseUrl;
    private readonly bool _enabled;
    private readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    public FirestoreSyncService(string projectId, bool enabled)
    {
        _baseUrl = $"https://firestore.googleapis.com/v1/projects/{projectId}/databases/(default)/documents";
        _enabled = enabled;
    }

    public async Task<List<T>> CargarColeccionAsync<T>(string coleccion)
    {
        var lista = new List<T>();
        if (!_enabled) return lista;

        try
        {
            var resp = await _http.GetAsync($"{_baseUrl}/{coleccion}?pageSize=100");
            if (!resp.IsSuccessStatusCode) return lista;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("documents", out var docs)) return lista;

            foreach (var item in docs.EnumerateArray())
            {
                if (item.TryGetProperty("fields", out var fields) &&
                    fields.TryGetProperty("payload", out var payloadField) &&
                    payloadField.TryGetProperty("stringValue", out var jsonStr))
                {
                    var obj = JsonSerializer.Deserialize<T>(jsonStr.GetString() ?? "", _jsonOpts);
                    if (obj != null) lista.Add(obj);
                }
            }
        }
        catch { /* Si Firestore no responde, continúa con respaldo local */ }
        return lista;
    }

    public async Task GuardarDocumentoAsync(string coleccion, string docId, object entidad, Dictionary<string, object> camposVisibles)
    {
        if (!_enabled) return;

        try
        {
            var fields = new Dictionary<string, object>
            {
                ["payload"] = new { stringValue = JsonSerializer.Serialize(entidad) }
            };

            foreach (var kv in camposVisibles)
            {
                fields[kv.Key] = kv.Value switch
                {
                    int i => new { integerValue = i.ToString() },
                    decimal d => new { doubleValue = (double)d },
                    double db => new { doubleValue = db },
                    bool b => new { booleanValue = b },
                    _ => new { stringValue = kv.Value?.ToString() ?? "" }
                };
            }

            var body = JsonSerializer.Serialize(new { fields });
            using var req = new HttpRequestMessage(HttpMethod.Patch, $"{_baseUrl}/{coleccion}/{docId}")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            await _http.SendAsync(req);
        }
        catch { }
    }

    public async Task EliminarDocumentoAsync(string coleccion, string docId)
    {
        if (!_enabled) return;

        try { await _http.DeleteAsync($"{_baseUrl}/{coleccion}/{docId}"); }
        catch { }
    }
}

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var port = Environment.GetEnvironmentVariable("PORT") ?? "10000";
        var publicApiUrl = Environment.GetEnvironmentVariable("PUBLIC_API_URL")?.Trim();
        if (string.IsNullOrWhiteSpace(publicApiUrl))
        {
            var renderHostname = Environment.GetEnvironmentVariable("RENDER_EXTERNAL_HOSTNAME")?.Trim();
            publicApiUrl = string.IsNullOrWhiteSpace(renderHostname)
                ? $"http://localhost:{port}"
                : $"https://{renderHostname}";
        }

        if (!Uri.TryCreate(publicApiUrl, UriKind.Absolute, out var publicApiUri) ||
            (publicApiUri.Scheme != Uri.UriSchemeHttp && publicApiUri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("PUBLIC_API_URL must be an absolute HTTP or HTTPS URL.");

        var publicApiBaseUrl = publicApiUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        var productImagesDirectory = Path.Combine(
            builder.Environment.ContentRootPath,
            "wwwroot",
            "images",
            "products");

        string ObtenerUrlImagenProducto(string? imagen)
        {
            if (string.IsNullOrWhiteSpace(imagen))
                return "";

            var nombreArchivo = Path.GetFileName(imagen.Trim().Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(nombreArchivo) ||
                !File.Exists(Path.Combine(productImagesDirectory, nombreArchivo)))
                return imagen;

            return $"{publicApiBaseUrl}/images/products/{Uri.EscapeDataString(nombreArchivo)}";
        }

        builder.Services.AddOpenApi();
        builder.Services.AddCors(options =>
        {
            options.AddPolicy("AllowAll", policy =>
                policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
        });

        var app = builder.Build();
        app.UseCors("AllowAll");
        app.UseStaticFiles();
        app.MapOpenApi(); // Disponible en /openapi/v1.json

        var firebaseProjectId = Environment.GetEnvironmentVariable("FIREBASE_PROJECT_ID") ?? "tecnomarket-pwa";
        var firestoreSyncEnabled = bool.TryParse(
            Environment.GetEnvironmentVariable("FIRESTORE_SYNC_ENABLED"),
            out var configuredFirestoreSync)
            && configuredFirestoreSync;
        var firestore = new FirestoreSyncService(firebaseProjectId, firestoreSyncEnabled);
        app.Logger.LogInformation("Firestore synchronization is {Status}.", firestoreSyncEnabled ? "enabled" : "disabled");
        var syncLock = new object();

        // Catálogo inicial (23 productos incluyendo tus 3 nuevos con fotos de estudio)
        var productosSeed = new List<Producto>
        {
            new() { Id = 1, Codigo = "GPU001", Nombre = "Tarjeta Gráfica RTX 4070 Super", Categoria = "Tarjetas Gráficas", Marca = "NVIDIA", Modelo = "GeForce RTX 4070 12GB", Garantia = "24 meses", Precio = 2899.90m, Stock = 10, Descuento = 10, Imagen = "./images/products/gpu-rtx4070.jpg", Descripcion = "GPU de alto rendimiento con arquitectura Ada Lovelace y DLSS 3.5" },
            new() { Id = 2, Codigo = "CPU001", Nombre = "Procesador AMD Ryzen 7 7800X3D", Categoria = "Procesadores", Marca = "AMD", Modelo = "Ryzen 7 7800X3D AM5", Garantia = "36 meses", Precio = 1899.00m, Stock = 15, Descuento = 5, Imagen = "./images/products/cpu-ryzen7.jpg", Descripcion = "Procesador de 8 núcleos y 16 hilos con tecnología 3D V-Cache para gaming" },
            new() { Id = 3, Codigo = "LAP001", Nombre = "Laptop ASUS ROG Zephyrus G16", Categoria = "Laptops", Marca = "ASUS", Modelo = "ROG G16 2026", Garantia = "12 meses", Precio = 6499.00m, Stock = 6, Descuento = 15, Imagen = "./images/products/laptop-rog-zephyrus.jpg", Descripcion = "Laptop gamer ultraligera con pantalla OLED 240Hz y RTX 4070" },
            new() { Id = 4, Codigo = "MON001", Nombre = "Monitor Gamer LG UltraGear 27\"", Categoria = "Monitores", Marca = "LG", Modelo = "27GP850-B QHD", Garantia = "24 meses", Precio = 1399.90m, Stock = 12, Descuento = 10, Imagen = "./images/products/monitor-lg-ultragear.jpg", Descripcion = "Monitor IPS QHD 180Hz con 1ms de tiempo de respuesta" },
            new() { Id = 5, Codigo = "TEC001", Nombre = "Teclado Mecánico Keychron K8 Pro", Categoria = "Periféricos", Marca = "Keychron", Modelo = "K8 Pro QMK/VIA", Garantia = "12 meses", Precio = 449.90m, Stock = 20, Descuento = 5, Imagen = "./images/products/teclado-keychron-k8.jpg", Descripcion = "Teclado mecánico inalámbrico TKL con switches Gateron e iluminación RGB" },
            new() { Id = 6, Codigo = "MOU001", Nombre = "Mouse Logitech G Pro X Superlight 2", Categoria = "Periféricos", Marca = "Logitech", Modelo = "Superlight 2 Lightspeed", Garantia = "24 meses", Precio = 599.90m, Stock = 18, Descuento = 10, Imagen = "./images/products/per-mouse-gpro.jpg", Descripcion = "Mouse gamer inalámbrico ultraligero de 60g con sensor HERO 2" },
            new() { Id = 7, Codigo = "SSD001", Nombre = "SSD NVMe Samsung 990 PRO 2TB", Categoria = "Almacenamiento", Marca = "Samsung", Modelo = "MZ-V9P2T0B PCIe 4.0", Garantia = "36 meses", Precio = 799.90m, Stock = 25, Descuento = 12, Imagen = "./images/products/ssd-990pro.jpg", Descripcion = "Unidad de estado sólido M.2 con velocidades de hasta 7450 MB/s" },
            new() { Id = 8, Codigo = "RAM001", Nombre = "Memoria RAM Corsair Vengeance 32GB", Categoria = "Memorias RAM", Marca = "Corsair", Modelo = "DDR5 6000MHz Dual", Garantia = "36 meses", Precio = 549.90m, Stock = 22, Descuento = 8, Imagen = "./images/products/ram-ddr5-32gb.jpg", Descripcion = "Kit de 2x16GB DDR5 6000MHz optimizado para perfiles AMD EXPO e Intel XMP" },
            new() { Id = 9, Codigo = "MBD001", Nombre = "Placa Madre Gigabyte B650 AORUS Elite", Categoria = "Placas Madre", Marca = "Gigabyte", Modelo = "B650 AORUS Elite AX", Garantia = "24 meses", Precio = 999.90m, Stock = 9, Descuento = 10, Imagen = "./images/products/motherboard-b650.jpg", Descripcion = "Placa madre socket AM5 con Wi-Fi 6E, PCIe 5.0 M.2 y VRM digital" },
            new() { Id = 10, Codigo = "AUD001", Nombre = "Audífonos HyperX Cloud III Wireless", Categoria = "Audio", Marca = "HyperX", Modelo = "Cloud III Red/Black", Garantia = "12 meses", Precio = 529.90m, Stock = 14, Descuento = 15, Imagen = "./images/products/headphones-hyperx.jpg", Descripcion = "Audífonos inalámbricos para gaming con hasta 120 horas de batería" },
            new() { Id = 11, Codigo = "PSU001", Nombre = "Fuente Corsair RM850e 850W 80+ Gold", Categoria = "Fuentes de Poder", Marca = "Corsair", Modelo = "RM850e ATX 3.0", Garantia = "36 meses", Precio = 579.90m, Stock = 11, Descuento = 5, Imagen = "./images/products/psu-corsair.jpg", Descripcion = "Fuente de alimentación modular certificada 80 Plus Gold compatible con PCIe 5.0" },
            new() { Id = 12, Codigo = "REF001", Nombre = "Refrigeración Líquida NZXT Kraken 360", Categoria = "Refrigeración", Marca = "NZXT", Modelo = "Kraken 360 RGB", Garantia = "24 meses", Precio = 849.90m, Stock = 4, Descuento = 10, Imagen = "./images/products/cooler-nzxt.jpg", Descripcion = "Cooler líquido AIO de 360mm con pantalla LCD personalizable" },
            new() { Id = 13, Codigo = "CAS001", Nombre = "Case Lian Li O11 Dynamic EVO", Categoria = "Gabinetes", Marca = "Lian Li", Modelo = "O11D EVO Mid-Tower", Garantia = "12 meses", Precio = 729.90m, Stock = 8, Descuento = 10, Imagen = "./images/products/case-lianli.jpg", Descripcion = "Gabinete de doble cámara con paneles de vidrio templado y flujo de aire óptimo" },
            new() { Id = 14, Codigo = "CPU002", Nombre = "Procesador Intel Core i7-14700K", Categoria = "Procesadores", Marca = "Intel", Modelo = "Core i7 14va Gen LGA1700", Garantia = "36 meses", Precio = 1949.90m, Stock = 13, Descuento = 10, Imagen = "./images/products/cpu-i714700k.jpg", Descripcion = "Procesador híbrido de 20 núcleos y hasta 5.6 GHz para multitarea extrema" },
            new() { Id = 15, Codigo = "GPU002", Nombre = "Tarjeta Gráfica AMD Radeon RX 7800 XT", Categoria = "Tarjetas Gráficas", Marca = "SAPPHIRE", Modelo = "NITRO+ RX 7800 XT 16GB", Garantia = "24 meses", Precio = 2499.90m, Stock = 9, Descuento = 12, Imagen = "./images/products/gpu-rx7800xt.jpg", Descripcion = "Tarjeta de video con 16GB GDDR6 ideal para resolución 1440p Ultra" },
            new() { Id = 16, Codigo = "LAP002", Nombre = "Laptop Lenovo Legion Pro 5i Gen 9", Categoria = "Laptops", Marca = "Lenovo", Modelo = "Legion Pro 5i 16IRX9", Garantia = "12 meses", Precio = 5899.00m, Stock = 5, Descuento = 15, Imagen = "./images/products/laptop-lenovo-legion.jpg", Descripcion = "Potente laptop para ingeniería y gaming con Core i9 y 32GB de RAM" },
            new() { Id = 17, Codigo = "MON002", Nombre = "Monitor Curvo Samsung Odyssey G5 32\"", Categoria = "Monitores", Marca = "Samsung", Modelo = "Odyssey G55C 165Hz", Garantia = "24 meses", Precio = 1199.90m, Stock = 10, Descuento = 10, Imagen = "./images/products/monitor-samsung-odyssey.jpg", Descripcion = "Monitor curvo 1000R WQHD con tasa de refresco de 165Hz y FreeSync" },
            new() { Id = 18, Codigo = "MIC001", Nombre = "Micrófono Condensador Elgato Wave:3", Categoria = "Audio", Marca = "Elgato", Modelo = "Wave:3 USB-C", Garantia = "12 meses", Precio = 649.90m, Stock = 16, Descuento = 5, Imagen = "./images/products/microphone-elgato.jpg", Descripcion = "Micrófono profesional para streaming y podcast con tecnología Clipguard" },
            new() { Id = 19, Codigo = "ROU001", Nombre = "Router Gamer TP-Link Archer GX90", Categoria = "Redes", Marca = "TP-Link", Modelo = "Archer GX90 AX6600", Garantia = "24 meses", Precio = 899.90m, Stock = 8, Descuento = 20, Imagen = "./images/products/router-tplink.jpg", Descripcion = "Router Tri-Banda Wi-Fi 6 con banda dedicada para juegos y puerto 2.5 Gbps" },
            new() { Id = 20, Codigo = "SIL001", Nombre = "Silla Ergonómica Razer Iskur V2", Categoria = "Mobiliario", Marca = "Razer", Modelo = "Iskur V2 Adaptive", Garantia = "24 meses", Precio = 1799.90m, Stock = 3, Descuento = 10, Imagen = "./images/products/chair-razer.jpg", Descripcion = "Silla gamer con soporte lumbar adaptativo 6D para largas sesiones" },
            new() { Id = 21, Codigo = "MON003", Nombre = "Monitor LG UltraGear 27\" QHD 240Hz OLED", Categoria = "Monitores", Marca = "LG", Modelo = "27GR95QE-B OLED", Garantia = "24 meses", Precio = 2990.00m, Stock = 5, Descuento = 12, Imagen = "./images/products/mon-lg-oled.jpg", Descripcion = "Monitor gaming OLED 27\" QHD con 240Hz, 0.03ms GTG y G-Sync" },
            new() { Id = 22, Codigo = "TEC002", Nombre = "Teclado Mecánico Keychron Q1 Pro RGB", Categoria = "Periféricos", Marca = "Keychron", Modelo = "Q1 Pro 75% CNC", Garantia = "12 meses", Precio = 690.00m, Stock = 11, Descuento = 8, Imagen = "./images/products/per-teclado-q1.jpg", Descripcion = "Teclado mecánico custom 75% de aluminio CNC inalámbrico con perilla metálica" },
            new() { Id = 23, Codigo = "LAP003", Nombre = "Laptop ASUS ROG Strix G16 i9 / RTX 4060", Categoria = "Laptops", Marca = "ASUS", Modelo = "ROG Strix G16 G614", Garantia = "12 meses", Precio = 6490.00m, Stock = 4, Descuento = 10, Imagen = "./images/products/lap-rog-strix.jpg", Descripcion = "Laptop gaming con Intel Core i9-13980HX, RTX 4060 8GB, 16GB DDR5 y 165Hz" }
        };

        var promocionesSeed = new List<Promocion>
        {
            new() { Id = 1, Titulo = "Cyber Ingeniería & Gaming", Descripcion = "Descuento directo en GPUs RTX/Radeon y procesadores Ryzen/Intel.", DescuentoPorcentaje = 15, Activa = true },
            new() { Id = 2, Titulo = "Pack Upgrade NVMe + DDR5", Descripcion = "Mejora tu PC con SSD PCIe 4.0 y memoria DDR5 6000MHz.", DescuentoPorcentaje = 10, Activa = true },
            new() { Id = 3, Titulo = "Semana OLED 240Hz", Descripcion = "Bono especial en monitores UltraGear OLED para setups competitivos.", DescuentoPorcentaje = 12, Activa = true }
        };

        // Cargar desde Firestore al iniciar; si está vacío, sembrar datos iniciales en la nube
        var productos = (await firestore.CargarColeccionAsync<Producto>("productos")).OrderBy(p => p.Id).ToList();
        var sembrarProductosIniciales = productos.Count == 0;
        if (sembrarProductosIniciales)
        {
            productos = productosSeed;
        }

        foreach (var producto in productos)
            producto.Imagen = ObtenerUrlImagenProducto(producto.Imagen);

        if (sembrarProductosIniciales)
        {
            foreach (var p in productos)
                await firestore.GuardarDocumentoAsync("productos", $"prod-{p.Id}", p, new()
                {
                    ["codigo"] = p.Codigo, ["nombre"] = p.Nombre, ["categoria"] = p.Categoria, ["precio"] = p.Precio, ["stock"] = p.Stock
                });
        }

        var promociones = (await firestore.CargarColeccionAsync<Promocion>("promociones")).OrderBy(p => p.Id).ToList();
        if (promociones.Count == 0)
        {
            promociones = promocionesSeed;
            foreach (var pr in promociones)
                await firestore.GuardarDocumentoAsync("promociones", $"promo-{pr.Id}", pr, new()
                {
                    ["titulo"] = pr.Titulo, ["descuentoPorcentaje"] = pr.DescuentoPorcentaje, ["activa"] = pr.Activa
                });
        }

        var pedidos = (await firestore.CargarColeccionAsync<Pedido>("pedidos")).OrderByDescending(p => p.Id).ToList();

        static Dictionary<string, object> CamposProducto(Producto p) => new()
        {
            ["codigo"] = p.Codigo, ["nombre"] = p.Nombre, ["categoria"] = p.Categoria, ["precio"] = p.Precio, ["stock"] = p.Stock
        };

        static Dictionary<string, object> CamposPedido(Pedido pe) => new()
        {
            ["codigoSeguimiento"] = pe.CodigoSeguimiento, ["cliente"] = pe.Cliente, ["estado"] = pe.Estado, ["total"] = pe.Total, ["fecha"] = pe.Fecha
        };

        // 1. Estado de la API
        app.MapGet("/", () => Results.Ok(new
        {
            mensaje = "API TECNOMARKET FUNCIONANDO",
            version = "3.0",
            persistencia = firestoreSyncEnabled
                ? $"Firebase Cloud Firestore ({firebaseProjectId})"
                : "Memoria local (sin sincronización con Firestore)",
            documentacion = "/openapi/v1.json",
            estado = "OK"
        }));

        // 2. CRUD de Productos sincronizado con Firestore
        app.MapGet("/api/productos", () => Results.Ok(productos));

        app.MapGet("/api/productos/{id:int}", (int id) =>
        {
            var producto = productos.FirstOrDefault(x => x.Id == id);
            return producto is null ? Results.NotFound(new { mensaje = $"No existe un producto con ID {id}" }) : Results.Ok(producto);
        });

        app.MapPost("/api/productos", async (Producto nuevo) =>
        {
            if (string.IsNullOrWhiteSpace(nuevo.Codigo) || string.IsNullOrWhiteSpace(nuevo.Nombre))
                return Results.BadRequest(new { mensaje = "Código y nombre son obligatorios." });
            if (nuevo.Precio < 0 || nuevo.Stock < 0 || nuevo.Descuento < 0 || nuevo.Descuento > 100)
                return Results.BadRequest(new { mensaje = "Valores numéricos fuera de rango." });
            nuevo.Imagen = ObtenerUrlImagenProducto(nuevo.Imagen);

            lock (syncLock)
            {
                nuevo.Id = productos.Count == 0 ? 1 : productos.Max(x => x.Id) + 1;
                productos.Add(nuevo);
            }
            await firestore.GuardarDocumentoAsync("productos", $"prod-{nuevo.Id}", nuevo, CamposProducto(nuevo));
            return Results.Created($"/api/productos/{nuevo.Id}", nuevo);
        });

        app.MapPut("/api/productos/{id:int}", async (int id, Producto datos) =>
        {
            Producto? producto;
            lock (syncLock)
            {
                producto = productos.FirstOrDefault(x => x.Id == id);
                if (producto is null) return Results.NotFound(new { mensaje = $"No existe un producto con ID {id}" });
                if (datos.Precio < 0 || datos.Stock < 0 || datos.Descuento < 0 || datos.Descuento > 100)
                    return Results.BadRequest(new { mensaje = "Valores numéricos fuera de rango." });

                producto.Codigo = datos.Codigo;
                producto.Nombre = datos.Nombre;
                producto.Categoria = datos.Categoria;
                producto.Marca = datos.Marca;
                producto.Modelo = datos.Modelo;
                producto.Garantia = datos.Garantia;
                producto.Precio = datos.Precio;
                producto.Stock = datos.Stock;
                producto.Descuento = datos.Descuento;
                producto.Imagen = ObtenerUrlImagenProducto(datos.Imagen);
                producto.Descripcion = datos.Descripcion;
            }
            await firestore.GuardarDocumentoAsync("productos", $"prod-{producto.Id}", producto, CamposProducto(producto));
            return Results.Ok(producto);
        });

        app.MapDelete("/api/productos/{id:int}", async (int id) =>
        {
            Producto? producto;
            lock (syncLock)
            {
                producto = productos.FirstOrDefault(x => x.Id == id);
                if (producto is null) return Results.NotFound(new { mensaje = $"No existe un producto con ID {id}" });
                productos.Remove(producto);
            }
            await firestore.EliminarDocumentoAsync("productos", $"prod-{id}");
            return Results.Ok(new { mensaje = $"Producto {id} eliminado.", eliminado = producto });
        });

        // 3. Promociones
        app.MapGet("/api/promociones", () => Results.Ok(promociones.Where(p => p.Activa)));

        // 4. Pedidos: Flujo Cerrado (valida stock, aplica descuentos + IGV 18%, descuenta inventario, guarda en Firestore)
        app.MapGet("/api/pedidos", () => Results.Ok(pedidos));

        app.MapPost("/api/pedidos", async (CrearPedidoRequest req) =>
        {
            if (req.Items == null || req.Items.Count == 0)
                return Results.BadRequest(new { mensaje = "El carrito está vacío." });

            var documento = req.Documento?.Trim() ?? "";
            if (!Regex.IsMatch(documento, @"^(?:[0-9]{8}|[0-9]{11})$"))
                return Results.BadRequest(new { mensaje = "Ingresa un DNI válido de 8 dígitos o un RUC de 11 dígitos." });

            var detalles = new List<DetallePedido>();
            var productosModificados = new List<Producto>();
            Pedido nuevoPedido;

            lock (syncLock)
            {
                // Regla de negocio 1: Validar stock disponible antes de confirmar
                foreach (var item in req.Items)
                {
                    if (item.Cantidad <= 0)
                        return Results.BadRequest(new { mensaje = "La cantidad debe ser mayor a cero." });

                    var prod = productos.FirstOrDefault(p => p.Id == item.ProductoId);
                    if (prod is null)
                        return Results.BadRequest(new { mensaje = $"Producto #{item.ProductoId} no encontrado." });
                    if (prod.Stock < item.Cantidad)
                        return Results.Conflict(new { mensaje = $"Stock insuficiente para {prod.Nombre}. Disponible: {prod.Stock}." });
                }

                // Regla de negocio 2: Descontar stock y calcular montos con descuento del producto
                decimal totalConIgv = 0;
                foreach (var item in req.Items)
                {
                    var prod = productos.First(p => p.Id == item.ProductoId);
                    prod.Stock -= item.Cantidad;
                    productosModificados.Add(prod);

                    var precioFinalUnit = Math.Round(prod.Precio * (1 - (prod.Descuento / 100m)), 2);
                    var subItem = Math.Round(precioFinalUnit * item.Cantidad, 2);
                    totalConIgv += subItem;

                    detalles.Add(new DetallePedido
                    {
                        ProductoId = prod.Id,
                        Codigo = prod.Codigo,
                        Nombre = prod.Nombre,
                        Cantidad = item.Cantidad,
                        PrecioUnitario = precioFinalUnit,
                        DescuentoPorcentaje = prod.Descuento,
                        Subtotal = subItem
                    });
                }

                var subtotalSinIgv = Math.Round(totalConIgv / 1.18m, 2);
                var igv = Math.Round(totalConIgv - subtotalSinIgv, 2);
                var nextId = pedidos.Count == 0 ? 1 : pedidos.Max(p => p.Id) + 1;

                nuevoPedido = new Pedido
                {
                    Id = nextId,
                    CodigoSeguimiento = $"TM-2026-{nextId:D4}",
                    Cliente = string.IsNullOrWhiteSpace(req.Cliente) ? "Cliente TecnoMarket" : req.Cliente.Trim(),
                    Documento = req.Documento?.Trim() ?? "",
                    MetodoPago = string.IsNullOrWhiteSpace(req.MetodoPago) ? "Yape / Plin" : req.MetodoPago,
                    Subtotal = subtotalSinIgv,
                    Igv = igv,
                    Total = totalConIgv,
                    Fecha = DateTime.UtcNow.AddHours(-5).ToString("dd/MM/yyyy HH:mm"),
                    Estado = "Pendiente",
                    Items = detalles
                };
                pedidos.Insert(0, nuevoPedido);
            }

            // Persistir pedido y nuevo stock en Cloud Firestore
            await firestore.GuardarDocumentoAsync("pedidos", $"ped-{nuevoPedido.Id}", nuevoPedido, CamposPedido(nuevoPedido));
            foreach (var pm in productosModificados)
                await firestore.GuardarDocumentoAsync("productos", $"prod-{pm.Id}", pm, CamposProducto(pm));

            return Results.Created($"/api/pedidos/{nuevoPedido.Id}", nuevoPedido);
        });

        // Cambiar estado de un pedido (Flujo Admin)
        app.MapPut("/api/pedidos/{id:int}/estado", async (int id, ActualizarEstadoRequest req) =>
        {
            var estadosValidos = new[] { "Pendiente", "Pagado", "En Preparación", "Listo para Recojo", "Entregado", "Cancelado" };
            if (!estadosValidos.Contains(req.Estado))
                return Results.BadRequest(new { mensaje = "Estado no válido." });

            Pedido? pedido;
            lock (syncLock)
            {
                pedido = pedidos.FirstOrDefault(p => p.Id == id);
                if (pedido is null) return Results.NotFound(new { mensaje = $"Pedido #{id} no encontrado." });
                pedido.Estado = req.Estado;
            }

            await firestore.GuardarDocumentoAsync("pedidos", $"ped-{pedido.Id}", pedido, CamposPedido(pedido));
            return Results.Ok(pedido);
        });

        // 5. Seguimiento público de pedido por código (sin necesidad de login)
        app.MapGet("/api/seguimiento/{codigo}", (string codigo) =>
        {
            var pedido = pedidos.FirstOrDefault(p =>
                p.CodigoSeguimiento.Equals(codigo.Trim(), StringComparison.OrdinalIgnoreCase));
            return pedido is null
                ? Results.NotFound(new { mensaje = $"No se encontró ningún pedido con código {codigo}." })
                : Results.Ok(pedido);
        });

        // 6. Resumen analítico para Dashboard Admin (alertas de stock + métricas por categoría)
        app.MapGet("/api/dashboard/resumen", () =>
        {
            var alertasStock = productos.Where(p => p.Stock <= 5).OrderBy(p => p.Stock).ToList();
            var ingresosTotales = pedidos.Where(p => p.Estado != "Cancelado").Sum(p => p.Total);
            var porCategoria = productos
                .GroupBy(p => p.Categoria)
                .Select(g => new { categoria = g.Key, stock = g.Sum(x => x.Stock), valor = g.Sum(x => x.Precio * x.Stock) })
                .OrderByDescending(x => x.valor)
                .ToList();

            return Results.Ok(new
            {
                totalProductos = productos.Count,
                totalStock = productos.Sum(p => p.Stock),
                valorInventario = productos.Sum(p => p.Precio * p.Stock),
                totalPedidos = pedidos.Count,
                ingresosTotales,
                alertasStock,
                porCategoria
            });
        });

        var host = builder.Environment.IsDevelopment() ? "localhost" : "0.0.0.0";
        app.Run($"http://{host}:{port}");
    }
}