using System.Runtime.InteropServices;
using System.Text.Json;

namespace Sgdi.Firmador;

/// <summary>
/// Escaneo hacia un lote de digitalización del SGDI: elige el escáner y cómo escanear, muestra las páginas para girarlas,
/// reordenarlas, quitarlas o marcar las hojas en blanco, y las envía. El servidor reconoce el texto y separa los documentos.
/// </summary>
public sealed class VentanaEscaneo : Form
{
    private sealed record Opcion<T>(string Texto, T Valor)
    {
        public override string ToString() => Texto;
    }

    private sealed record Preferencias(string? Escaner, int Origen, int Color, int Dpi, int Separacion);

    private static readonly string RutaPreferencias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SGDI", "escaner.json");
    private static readonly Color Azul = Color.FromArgb(29, 41, 88);

    private readonly Solicitud solicitud;
    private readonly HttpClient cliente;
    private readonly string carpeta = Path.Combine(Path.GetTempPath(), "SgdiEscaneo", Guid.NewGuid().ToString("N"));
    private readonly List<PaginaEscaneada> paginas = [];
    private SesionEscaneo? sesion;
    private volatile bool detener;
    private bool ocupado;

    private readonly Label titulo = new() { AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = Azul, Text = "Consultando el lote…" };
    private readonly Label detalle = new() { AutoSize = true, MaximumSize = new Size(640, 0), ForeColor = Color.FromArgb(70, 70, 70) };
    private readonly TextBox codigo = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 6, Width = 130, Font = new Font("Consolas", 16f) };
    private readonly ComboBox escaneres = Combo(270);
    private readonly ComboBox origen = Combo(270);
    private readonly ComboBox color = Combo(270);
    private readonly ComboBox resolucion = Combo(270);
    private readonly ComboBox separacion = Combo(270);
    private readonly NumericUpDown cadaN = new() { Minimum = 1, Maximum = 500, Value = 1, Width = 70, Enabled = false };
    private readonly CheckBox quitarBlancas = new() { Text = "Quitar las páginas en blanco", Checked = true, AutoSize = true };
    private readonly Label ayudaSeparacion = new() { AutoSize = true, MaximumSize = new Size(270, 0), ForeColor = Color.Gray, Font = new Font("Segoe UI", 8.5f) };
    private readonly Button actualizar = new() { Text = "Actualizar", AutoSize = true };
    private readonly Button escanear = new() { Text = "Escanear", Width = 270, Height = 44, Font = new Font("Segoe UI", 11f, FontStyle.Bold), BackColor = Azul, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
    private readonly Button detenerBoton = new() { Text = "Detener después de esta hoja", Width = 270, Height = 32, Visible = false };
    private readonly Button importar = new() { Text = "Agregar imágenes desde archivos…", Width = 270, Height = 32 };
    private readonly Button girarIzq = Boton("⟲ Girar");
    private readonly Button girarDer = Boton("⟳ Girar");
    private readonly Button antes = Boton("◀ Mover");
    private readonly Button despues = Boton("Mover ▶");
    private readonly Button blanco = Boton("Marcar / desmarcar en blanco");
    private readonly Button quitar = Boton("Quitar");
    private readonly Label cuenta = new() { AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(12, 9, 0, 0) };
    private readonly ListView lista = new() { Dock = DockStyle.Fill, View = View.LargeIcon, MultiSelect = true, HideSelection = false, BackColor = Color.FromArgb(244, 246, 250) };
    private readonly ImageList miniaturas = new() { ImageSize = new Size(120, 155), ColorDepth = ColorDepth.Depth24Bit };
    private readonly Label estado = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(90, 90, 90) };
    private readonly ProgressBar barra = new() { Width = 200, Height = 18, Visible = false, Margin = new Padding(8, 14, 8, 0) };
    private readonly Button enviar = new() { Text = "Enviar al SGDI", Width = 170, Height = 38, Enabled = false, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
    private readonly Button cancelar = new() { Text = "Cancelar", Width = 110, Height = 38 };

    public VentanaEscaneo(Solicitud solicitud)
    {
        this.solicitud = solicitud;
        cliente = Protocolo.Cliente(solicitud.Servidor);
        cliente.Timeout = TimeSpan.FromMinutes(5);
        Directory.CreateDirectory(carpeta);
        Text = "Escaneo hacia el SGDI";
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1120, 720);
        MinimumSize = new Size(900, 600);
        lista.LargeImageList = miniaturas;

        // Encabezado: el lote y el código del navegador.
        var cab = new TableLayoutPanel { Dock = DockStyle.Top, Height = 92, ColumnCount = 2, Padding = new Padding(16, 10, 16, 6), BackColor = Color.White };
        cab.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cab.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var info = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        info.Controls.Add(titulo);
        info.Controls.Add(detalle);
        cab.Controls.Add(info, 0, 0);
        var cod = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        cod.Controls.Add(new Label { Text = "Código que muestra el SGDI", AutoSize = true, ForeColor = Color.Gray });
        cod.Controls.Add(codigo);
        cab.Controls.Add(cod, 1, 0);

        // Panel izquierdo: escáner y separación.
        var izq = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 300, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14, 10, 8, 10) };
        izq.Controls.Add(Titulo("Escáner"));
        izq.Controls.Add(escaneres);
        izq.Controls.Add(actualizar);
        izq.Controls.Add(Etiqueta("Origen del papel"));
        izq.Controls.Add(origen);
        izq.Controls.Add(Etiqueta("Color"));
        izq.Controls.Add(color);
        izq.Controls.Add(Etiqueta("Resolución"));
        izq.Controls.Add(resolucion);
        escanear.Margin = new Padding(3, 14, 3, 4);
        izq.Controls.Add(escanear);
        izq.Controls.Add(detenerBoton);
        izq.Controls.Add(importar);
        var sep = Titulo("Documentos");
        sep.Margin = new Padding(3, 18, 3, 3);
        izq.Controls.Add(sep);
        izq.Controls.Add(Etiqueta("Cómo separarlos"));
        izq.Controls.Add(separacion);
        var filaN = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        filaN.Controls.Add(new Label { Text = "Cada", AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
        filaN.Controls.Add(cadaN);
        filaN.Controls.Add(new Label { Text = "páginas", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
        izq.Controls.Add(filaN);
        izq.Controls.Add(quitarBlancas);
        izq.Controls.Add(ayudaSeparacion);

        // Centro: herramientas de página y miniaturas.
        var herramientas = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(6, 6, 6, 0), WrapContents = false };
        foreach (var b in new[] { girarIzq, girarDer, antes, despues, blanco, quitar }) herramientas.Controls.Add(b);
        herramientas.Controls.Add(cuenta);
        var centro = new Panel { Dock = DockStyle.Fill };
        centro.Controls.Add(lista);
        centro.Controls.Add(herramientas);

        // Pie: estado, avance y botones.
        var pie = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 58, ColumnCount = 4, Padding = new Padding(14, 6, 14, 6), BackColor = Color.White };
        pie.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pie.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pie.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pie.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pie.Controls.Add(estado, 0, 0);
        pie.Controls.Add(barra, 1, 0);
        pie.Controls.Add(cancelar, 2, 0);
        pie.Controls.Add(enviar, 3, 0);

        Controls.Add(centro);
        Controls.Add(izq);
        Controls.Add(pie);
        Controls.Add(cab);

        origen.Items.AddRange([new Opcion<OrigenPapel>("Alimentador (una cara)", OrigenPapel.Alimentador),
            new Opcion<OrigenPapel>("Alimentador (doble cara)", OrigenPapel.AlimentadorDobleCara), new Opcion<OrigenPapel>("Cama plana (una hoja)", OrigenPapel.CamaPlana)]);
        color.Items.AddRange([new Opcion<ModoColor>("Escala de grises (recomendado)", ModoColor.Grises), new Opcion<ModoColor>("Color", ModoColor.Color),
            new Opcion<ModoColor>("Blanco y negro", ModoColor.BlancoNegro)]);
        resolucion.Items.AddRange([new Opcion<int>("200 ppp (liviano)", 200), new Opcion<int>("300 ppp (recomendado: archivo y OCR)", 300),
            new Opcion<int>("400 ppp", 400), new Opcion<int>("600 ppp (planos, letra muy pequeña)", 600)]);
        origen.SelectedIndex = 0;
        color.SelectedIndex = 0;
        resolucion.SelectedIndex = 1;

        escanear.Enabled = importar.Enabled = false;
        actualizar.Click += async (_, _) => await ListarEscaneresAsync();
        escanear.Click += async (_, _) => await EscanearAsync();
        detenerBoton.Click += (_, _) => { detener = true; detenerBoton.Enabled = false; detenerBoton.Text = "Deteniendo…"; };
        importar.Click += async (_, _) => await ImportarAsync();
        separacion.SelectedIndexChanged += (_, _) => AlCambiarSeparacion();
        girarIzq.Click += (_, _) => Girar(false);
        girarDer.Click += (_, _) => Girar(true);
        antes.Click += (_, _) => Mover(-1);
        despues.Click += (_, _) => Mover(1);
        blanco.Click += (_, _) => MarcarBlanco();
        quitar.Click += (_, _) => Quitar();
        lista.SelectedIndexChanged += (_, _) => ActualizarBotones();
        lista.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) Quitar(); };
        enviar.Click += async (_, _) => await EnviarAsync();
        cancelar.Click += (_, _) => Close();
        FormClosing += AlCerrar;
        Shown += async (_, _) => await CargarAsync();
        ActualizarBotones();
    }

    private static ComboBox Combo(int ancho) => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = ancho };
    private static Button Boton(string texto) => new() { Text = texto, AutoSize = true, Height = 30 };
    private static Label Titulo(string t) => new() { Text = t, AutoSize = true, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), ForeColor = Azul, Margin = new Padding(3, 4, 3, 3) };
    private static Label Etiqueta(string t) => new() { Text = t, AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(3, 8, 3, 1) };

    private async Task CargarAsync()
    {
        try
        {
            sesion = await ProtocoloEscaneo.SesionAsync(cliente, solicitud.Token, CancellationToken.None);
            if (Version.TryParse(sesion.VersionMinima, out var min) && Version.TryParse(Protocolo.Version, out var v) && v < min)
                throw new ErrorAgente($"Este agente (versión {Protocolo.Version}) está desactualizado; se requiere {sesion.VersionMinima}. Instale la versión más reciente.");
            titulo.Text = $"Lote {sesion.Lote} · {sesion.Descripcion}";
            detalle.Text = $"Destino: {sesion.Destino} · Nivel {sesion.NivelAcceso}{(sesion.Persona is null ? "" : $" · Solicitado por {sesion.Persona}")}\n"
                + $"Sitio: {solicitud.Servidor.GetLeftPart(UriPartial.Authority)} · la autorización vence a las {sesion.VenceEn.ToLocalTime():HH:mm}.";
            if (sesion.Ia) separacion.Items.Add(new Opcion<ModoSeparacion>("Separar con IA (recomendado)", ModoSeparacion.Ia));
            separacion.Items.AddRange([new Opcion<ModoSeparacion>("Todo es un solo documento", ModoSeparacion.Unico),
                new Opcion<ModoSeparacion>("Una hoja en blanco separa cada documento", ModoSeparacion.HojaSeparadora),
                new Opcion<ModoSeparacion>("Cada cierta cantidad de páginas", ModoSeparacion.CadaN)]);
            var pref = LeerPreferencias();
            separacion.SelectedIndex = Math.Clamp(pref?.Separacion ?? 0, 0, separacion.Items.Count - 1);
            if (pref is not null)
            {
                origen.SelectedIndex = Math.Clamp(pref.Origen, 0, origen.Items.Count - 1);
                color.SelectedIndex = Math.Clamp(pref.Color, 0, color.Items.Count - 1);
                var i = resolucion.Items.Cast<Opcion<int>>().ToList().FindIndex(o => o.Valor == pref.Dpi);
                if (i >= 0) resolucion.SelectedIndex = i;
            }
            importar.Enabled = true;
            codigo.Focus();
            await ListarEscaneresAsync(pref?.Escaner);
        }
        catch (Exception ex) when (ex is ErrorAgente or HttpRequestException or TaskCanceledException)
        {
            Avisar(ex is ErrorAgente ? ex.Message : $"No se pudo contactar al servidor ({ex.Message}).", true);
        }
    }

    private async Task ListarEscaneresAsync(string? preferido = null)
    {
        preferido ??= (escaneres.SelectedItem as DispositivoEscaner)?.Id;
        escaneres.Items.Clear();
        escanear.Enabled = false;
        Avisar("Buscando escáneres…");
        try
        {
            var l = await Escaner.EnStaAsync(Escaner.Listar);
            foreach (var d in l) escaneres.Items.Add(d);
            if (l.Count == 0)
            {
                Avisar("No se encontró ningún escáner (WIA). Revise que esté encendido y con su controlador instalado; también puede agregar imágenes desde archivos.");
                return;
            }
            escaneres.SelectedIndex = Math.Max(0, l.FindIndex(d => d.Id == preferido));
            escanear.Enabled = sesion is not null;
            Avisar(paginas.Count == 0 ? "Coloque las hojas en el escáner y pulse «Escanear»." : $"{paginas.Count} página(s) listas.");
        }
        catch (Exception ex) when (ex is ErrorAgente or COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Avisar(ex is ErrorAgente ? ex.Message : $"No se pudo consultar los escáneres ({ex.Message}). Puede agregar imágenes desde archivos.", true);
        }
    }

    private int Dpi => (resolucion.SelectedItem as Opcion<int>)?.Valor ?? 300;
    private ModoSeparacion Modo => (separacion.SelectedItem as Opcion<ModoSeparacion>)?.Valor ?? ModoSeparacion.Unico;

    private void AlCambiarSeparacion()
    {
        cadaN.Enabled = Modo == ModoSeparacion.CadaN;
        var separadoras = Modo == ModoSeparacion.HojaSeparadora;
        quitarBlancas.Enabled = !separadoras;
        if (separadoras) quitarBlancas.Checked = true;
        ayudaSeparacion.Text = Modo switch
        {
            ModoSeparacion.Ia => "La IA lee cada página (texto y diseño) y decide dónde empieza cada documento; además propone título, tipo, fecha y remitente. Usted lo revisa en el SGDI.",
            ModoSeparacion.HojaSeparadora => "Ponga una hoja en blanco entre documento y documento. Las hojas en blanco no se guardan.",
            ModoSeparacion.CadaN => "Útil para formularios de igual largo (por ejemplo, cada 2 páginas).",
            _ => sesion?.Ia == false ? "La IA no está disponible para el nivel de acceso de este lote." : "Todas las páginas forman un único documento.",
        };
    }

    private async Task EscanearAsync()
    {
        if (escaneres.SelectedItem is not DispositivoEscaner d) { Avisar("Elija un escáner.", true); return; }
        var (org, col, dpi) = (((Opcion<OrigenPapel>)origen.SelectedItem!).Valor, ((Opcion<ModoColor>)color.SelectedItem!).Valor, Dpi);
        detener = false;
        Ocupado(true);
        detenerBoton.Visible = org != OrigenPapel.CamaPlana;
        detenerBoton.Enabled = true;
        detenerBoton.Text = "Detener después de esta hoja";
        var antesDe = paginas.Count;
        Avisar($"Escaneando con {d.Nombre}…");
        try
        {
            var n = await Escaner.EnStaAsync(() => Escaner.Escanear(d.Id, org, col, dpi, carpeta, ruta =>
            {
                var nuevas = Imagenes.Preparar(ruta, carpeta, dpi, true);
                BeginInvoke(() =>
                {
                    paginas.AddRange(nuevas);
                    Refrescar(paginas.Count - 1);
                    Avisar($"Escaneando… {paginas.Count - antesDe} página(s).");
                });
            }, () => detener));
            GuardarPreferencias();
            Avisar(n == 0 ? "No se escaneó ninguna página." : $"Listo: {n} página(s) más. Revise el orden y envíe, o coloque más hojas y siga escaneando.");
        }
        catch (Exception ex) when (ex is ErrorAgente or COMException or InvalidCastException or IOException or ExternalException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Avisar(ex is ErrorAgente ? ex.Message : $"No se pudo escanear ({ex.Message}).", true);
        }
        finally
        {
            detenerBoton.Visible = false;
            Ocupado(false);
        }
    }

    private async Task ImportarAsync()
    {
        using var dlg = new OpenFileDialog
        {
            Multiselect = true, Title = "Agregar páginas escaneadas",
            Filter = "Imágenes escaneadas|*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.bmp|Todos los archivos|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Ocupado(true);
        var dpi = Dpi;
        try
        {
            foreach (var f in dlg.FileNames.Order(StringComparer.CurrentCultureIgnoreCase))
            {
                Avisar($"Preparando {Path.GetFileName(f)}…");
                paginas.AddRange(await Task.Run(() => Imagenes.Preparar(f, carpeta, dpi, false)));
                Refrescar(paginas.Count - 1);
            }
            Avisar($"{paginas.Count} página(s) listas.");
        }
        catch (Exception ex) when (ex is OutOfMemoryException or ArgumentException or IOException or ExternalException)
        {
            // GDI+ informa los formatos que no reconoce como «memoria insuficiente».
            Avisar($"No se pudo leer una imagen ({ex.Message}).", true);
        }
        finally { Ocupado(false); }
    }

    private List<int> Seleccion() => lista.SelectedIndices.Cast<int>().Order().ToList();

    private void Girar(bool derecha)
    {
        foreach (var i in Seleccion()) Imagenes.Girar(paginas[i], derecha);
        Refrescar();
    }

    private void Mover(int paso)
    {
        var sel = Seleccion();
        if (sel.Count == 0 || (paso < 0 && sel[0] == 0) || (paso > 0 && sel[^1] == paginas.Count - 1)) return;
        foreach (var i in paso < 0 ? sel : Enumerable.Reverse(sel))
            (paginas[i], paginas[i + paso]) = (paginas[i + paso], paginas[i]);
        Refrescar(seleccionar: sel.Select(i => i + paso));
    }

    private void MarcarBlanco()
    {
        var sel = Seleccion();
        foreach (var i in sel) paginas[i].EnBlanco = !paginas[i].EnBlanco;
        Refrescar(seleccionar: sel);
    }

    private void Quitar()
    {
        var sel = Seleccion();
        if (sel.Count == 0) return;
        foreach (var i in Enumerable.Reverse(sel))
        {
            try { File.Delete(paginas[i].Ruta); } catch (IOException) { }
            paginas.RemoveAt(i);
        }
        Refrescar();
    }

    /// <summary>Rehace las miniaturas (las hojas en blanco se ven atenuadas y rotuladas).</summary>
    private void Refrescar(int? visible = null, IEnumerable<int>? seleccionar = null)
    {
        lista.BeginUpdate();
        lista.Items.Clear();
        foreach (Image i in miniaturas.Images) i.Dispose();
        miniaturas.Images.Clear();
        using var fuente = new Font("Segoe UI", 9f, FontStyle.Bold);
        for (var n = 0; n < paginas.Count; n++)
        {
            var p = paginas[n];
            var lienzo = new Bitmap(120, 155);
            using (var g = Graphics.FromImage(lienzo))
            using (var img = Imagenes.DesdeBytes(p.Miniatura))
            {
                g.Clear(Color.White);
                var e = Math.Min(118.0 / img.Width, 153.0 / img.Height);
                var (w, h) = ((int)(img.Width * e), (int)(img.Height * e));
                g.DrawImage(img, (120 - w) / 2, (155 - h) / 2, w, h);
                if (p.EnBlanco)
                {
                    using var velo = new SolidBrush(Color.FromArgb(150, 255, 240, 200));
                    g.FillRectangle(velo, 0, 0, 120, 155);
                    TextRenderer.DrawText(g, "EN BLANCO", fuente, new Rectangle(0, 60, 120, 30), Color.FromArgb(160, 110, 0), TextFormatFlags.HorizontalCenter);
                }
                g.DrawRectangle(Pens.Silver, 0, 0, 119, 154);
            }
            miniaturas.Images.Add(lienzo);
            lista.Items.Add(new ListViewItem($"{n + 1}{(p.EnBlanco ? " · en blanco" : "")}", n));
        }
        foreach (var i in seleccionar ?? []) if (i >= 0 && i < lista.Items.Count) lista.Items[i].Selected = true;
        lista.EndUpdate();
        if (visible is { } v && v >= 0 && v < lista.Items.Count) lista.EnsureVisible(v);
        ActualizarBotones();
    }

    private void ActualizarBotones()
    {
        var hay = lista.SelectedIndices.Count > 0 && !ocupado;
        girarIzq.Enabled = girarDer.Enabled = antes.Enabled = despues.Enabled = blanco.Enabled = quitar.Enabled = hay;
        var blancas = paginas.Count(p => p.EnBlanco);
        cuenta.Text = paginas.Count == 0 ? "Sin páginas" : $"{paginas.Count} página(s){(blancas > 0 ? $" · {blancas} en blanco" : "")}";
        enviar.Enabled = paginas.Count > 0 && sesion is not null && !ocupado;
        enviar.Text = paginas.Count > 0 ? $"Enviar {paginas.Count} página(s)" : "Enviar al SGDI";
    }

    private void Ocupado(bool si)
    {
        ocupado = si;
        escanear.Enabled = !si && sesion is not null && escaneres.SelectedItem is not null;
        importar.Enabled = !si && sesion is not null;
        actualizar.Enabled = separacion.Enabled = !si;
        ActualizarBotones();
    }

    private async Task EnviarAsync()
    {
        if (sesion is null || paginas.Count == 0) return;
        var cod = codigo.Text.Trim();
        if (cod.Length != 6) { Avisar("Digite el código de 6 caracteres que muestra el SGDI en su navegador.", true); codigo.Focus(); return; }
        if (paginas.Count > sesion.MaxPaginas) { Avisar($"Máximo {sesion.MaxPaginas} páginas por envío: envíe en partes.", true); return; }
        if (Modo == ModoSeparacion.HojaSeparadora && !paginas.Any(p => p.EnBlanco)
            && MessageBox.Show(this, "No hay hojas en blanco: todo quedará como un solo documento. ¿Enviar de todos modos?", "SGDI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        Ocupado(true);
        cancelar.Enabled = false;
        barra.Visible = true;
        barra.Maximum = paginas.Count;
        barra.Value = 0;
        try
        {
            var envio = paginas.Select((p, i) => new PaginaParaEnviar(i + 1, p.Ruta, p.Miniatura, p.EnBlanco, p.Dpi)).ToList();
            await ProtocoloEscaneo.EnviarPaginasAsync(cliente, solicitud.Token, cod, envio,
                new Progress<int>(n => { barra.Value = Math.Min(n, barra.Maximum); Avisar($"Enviando {n} de {envio.Count} páginas…"); }), CancellationToken.None);
            Avisar("Terminando el envío…");
            var total = await ProtocoloEscaneo.FinalizarAsync(cliente, solicitud.Token, cod, Modo, Modo == ModoSeparacion.CadaN ? (int)cadaN.Value : null,
                quitarBlancas.Checked, (escaneres.SelectedItem as DispositivoEscaner)?.Nombre, envio.Count, CancellationToken.None);
            GuardarPreferencias();
            MessageBox.Show(this, $"Se enviaron {total} página(s). El SGDI está reconociendo el texto y separando los documentos: en unos instantes aparecen en el lote para revisarlos.",
                "SGDI", MessageBoxButtons.OK, MessageBoxIcon.Information);
            paginas.Clear();
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) when (ex is ErrorAgente or HttpRequestException or TaskCanceledException or IOException)
        {
            Avisar(ex is ErrorAgente ? ex.Message : $"No se pudo enviar ({ex.Message}). Las páginas siguen aquí: vuelva a intentar.", true);
            barra.Visible = false;
            cancelar.Enabled = true;
            Ocupado(false);
        }
    }

    private void Avisar(string texto, bool error = false)
    {
        estado.ForeColor = error ? Color.Firebrick : Color.FromArgb(90, 90, 90);
        estado.Text = texto;
    }

    private void AlCerrar(object? sender, FormClosingEventArgs e)
    {
        if (ocupado && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
        if (paginas.Count > 0 && DialogResult != DialogResult.OK && e.CloseReason == CloseReason.UserClosing
            && MessageBox.Show(this, $"¿Descartar las {paginas.Count} página(s) escaneadas sin enviarlas?", "SGDI", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            e.Cancel = true;
    }

    private Preferencias? LeerPreferencias()
    {
        try { return File.Exists(RutaPreferencias) ? JsonSerializer.Deserialize<Preferencias>(File.ReadAllText(RutaPreferencias)) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private void GuardarPreferencias()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RutaPreferencias)!);
            File.WriteAllText(RutaPreferencias, JsonSerializer.Serialize(new Preferencias((escaneres.SelectedItem as DispositivoEscaner)?.Id, origen.SelectedIndex,
                color.SelectedIndex, Dpi, separacion.SelectedIndex)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            cliente.Dispose();
            foreach (Image i in miniaturas.Images) i.Dispose();
            miniaturas.Dispose();
            // Las imágenes en claro no quedan en el equipo.
            try { Directory.Delete(carpeta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        base.Dispose(disposing);
    }
}
