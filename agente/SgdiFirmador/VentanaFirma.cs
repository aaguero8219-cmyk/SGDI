using System.Security.Cryptography.X509Certificates;

namespace Sgdi.Firmador;

/// <summary>Muestra qué se firma y para qué sitio, pide el código del navegador y deja elegir el certificado.</summary>
public sealed class VentanaFirma : Form
{
    private readonly Solicitud solicitud;
    private readonly HttpClient cliente;
    private readonly Label estado = new() { AutoSize = false, Dock = DockStyle.Fill, ForeColor = Color.FromArgb(90, 90, 90) };
    private readonly TextBox codigo = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 6, Width = 140, Font = new Font("Consolas", 16f) };
    private readonly ComboBox certificados = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 520 };
    private readonly Button aceptar = new() { Width = 140, Height = 36 };
    private readonly Button cancelar = new() { Text = "Cancelar", Width = 110, Height = 36, DialogResult = DialogResult.Cancel };
    private SesionAgente? sesion;
    private List<X509Certificate2> lista = [];

    public VentanaFirma(Solicitud solicitud)
    {
        this.solicitud = solicitud;
        cliente = Protocolo.Cliente(solicitud.Servidor);
        Text = "Agente de firma de SGDI";
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(600, 430);
        CancelButton = cancelar;
        AcceptButton = aceptar;

        var p = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 9 };
        p.Controls.Add(new Label { Text = "Sitio que solicita", AutoSize = true, ForeColor = Color.Gray });
        p.Controls.Add(Etiqueta(solicitud.Servidor.GetLeftPart(UriPartial.Authority), true));
        p.Controls.Add(new Label { Text = "Qué va a hacer", AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(0, 10, 0, 0) });
        var descripcion = Etiqueta("Consultando la solicitud…", false);
        descripcion.Name = "descripcion";
        p.Controls.Add(descripcion);
        p.Controls.Add(new Label { Text = "Código que muestra su navegador", AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(0, 12, 0, 0) });
        p.Controls.Add(codigo);
        p.Controls.Add(new Label { Text = "Certificado", AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(0, 12, 0, 0) });
        p.Controls.Add(certificados);
        var botones = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Height = 50 };
        botones.Controls.Add(aceptar);
        botones.Controls.Add(cancelar);
        var pie = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Height = 90 };
        pie.Controls.Add(estado);
        pie.Controls.Add(botones);
        p.Controls.Add(pie);
        Controls.Add(p);
        aceptar.Enabled = false;
        aceptar.Click += async (_, _) => await AceptarAsync();
        Shown += async (_, _) => await CargarAsync();
    }

    private static Label Etiqueta(string texto, bool negrita) => new()
    {
        Text = texto, AutoSize = true, MaximumSize = new Size(550, 0), Font = new Font("Segoe UI", negrita ? 11f : 10f, negrita ? FontStyle.Bold : FontStyle.Regular),
    };

    private async Task CargarAsync()
    {
        try
        {
            sesion = await Protocolo.SesionAsync(cliente, solicitud.Token, CancellationToken.None);
            if (Version.TryParse(sesion.VersionMinima, out var min) && Version.TryParse(Protocolo.Version, out var v) && v < min)
                throw new ErrorAgente($"Este agente (versión {Protocolo.Version}) está desactualizado; se requiere {sesion.VersionMinima}. Instale la versión más reciente.");
            Controls.Find("descripcion", true)[0].Text = sesion.Descripcion + (sesion.Persona is null ? "" : $"\nSolicitado por: {sesion.Persona}");
            aceptar.Text = sesion.Tipo switch { "ingreso" => "Ingresar", "confirmacion" => "Confirmar", _ => sesion.Cantidad > 1 ? $"Firmar {sesion.Cantidad}" : "Firmar" };
            lista = Protocolo.Certificados(sesion.UsoRequerido);
            certificados.Items.Clear();
            foreach (var c in lista) certificados.Items.Add($"{c.GetNameInfo(X509NameType.SimpleName, false)} · emitido por {c.GetNameInfo(X509NameType.SimpleName, true)} · vence {c.NotAfter:dd/MM/yyyy}");
            if (lista.Count == 0)
            {
                estado.Text = sesion.UsoRequerido == "nonRepudiation"
                    ? "No se encontró un certificado de FIRMA. Conecte su tarjeta (o active su certificado) y vuelva a abrir el enlace."
                    : "No se encontró un certificado de AUTENTICACIÓN. Conecte su tarjeta y vuelva a abrir el enlace.";
                return;
            }
            certificados.SelectedIndex = 0;
            estado.Text = $"Vence {sesion.VenceEn.ToLocalTime():HH:mm}. El PIN lo pedirá el controlador de su tarjeta, no esta aplicación.";
            aceptar.Enabled = true;
            codigo.Focus();
        }
        catch (Exception ex) when (ex is ErrorAgente or HttpRequestException or TaskCanceledException)
        {
            Fallar(ex is ErrorAgente ? ex.Message : $"No se pudo contactar al servidor ({ex.Message}).");
        }
    }

    private async Task AceptarAsync()
    {
        if (sesion is null || certificados.SelectedIndex < 0) return;
        if (codigo.Text.Trim().Length != 6) { estado.Text = "Digite el código de 6 caracteres que muestra su navegador."; codigo.Focus(); return; }
        aceptar.Enabled = false;
        cancelar.Enabled = false;
        var cert = lista[certificados.SelectedIndex];
        try
        {
            estado.Text = "Validando el certificado con el servidor…";
            var datos = await Protocolo.EnviarCertificadoAsync(cliente, solicitud.Token, codigo.Text.Trim(), cert, CancellationToken.None);
            estado.Text = "Firmando: si se lo piden, digite el PIN en la ventana del controlador de su tarjeta…";
            Refresh();
            // Varios documentos: la tarjeta pide el PIN una vez (el controlador lo conserva durante la operación).
            var valores = datos.Elementos().Select(e => Protocolo.Firmar(cert, e, datos.Algoritmo)).ToList();
            estado.Text = sesion.Tipo == "ingreso" ? "Verificando…" : "Sellando y validando la firma (puede tardar unos segundos)…";
            var resultado = await Protocolo.EnviarFirmaAsync(cliente, solicitud.Token, valores, CancellationToken.None);
            MessageBox.Show(this, sesion.Tipo switch { "ingreso" => "Identidad verificada. Vuelva a su navegador.", "confirmacion" => "Cambio confirmado. Vuelva a su navegador.", _ => $"Firma completada ({resultado}). Vuelva a su navegador." },
                "SGDI", MessageBoxButtons.OK, MessageBoxIcon.Information);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) when (ex is ErrorAgente or HttpRequestException or TaskCanceledException)
        {
            cancelar.Enabled = true;
            Fallar(ex is ErrorAgente ? ex.Message : $"No se pudo contactar al servidor ({ex.Message}).");
        }
    }

    private void Fallar(string mensaje)
    {
        estado.ForeColor = Color.Firebrick;
        estado.Text = mensaje;
        aceptar.Enabled = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { cliente.Dispose(); foreach (var c in lista) c.Dispose(); }
        base.Dispose(disposing);
    }
}
