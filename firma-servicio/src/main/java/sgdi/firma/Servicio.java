package sgdi.firma;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Base64;
import java.util.List;
import java.util.Map;
import java.util.concurrent.Executors;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;

/**
 * Servicio INTERNO de firma digital de SGDI (solo lo llama la API, en la red interna, con una clave compartida).
 * Nunca recibe PIN ni llaves privadas de personas: solo documentos, certificados públicos y valores de firma.
 */
public final class Servicio {
    private static final ObjectMapper JSON = new ObjectMapper();
    private static final int MAXIMO = 64 * 1024 * 1024;

    public static void main(String[] args) throws Exception {
        int puerto = Integer.parseInt(env("SGDI_FIRMA_PUERTO", "8095"));
        String clave = env("SGDI_FIRMA_CLAVE", "");
        if (clave.length() < 16) throw new IllegalStateException("Defina SGDI_FIRMA_CLAVE (al menos 16 caracteres): la API la envía en cada solicitud.");
        Path datos = Path.of(env("SGDI_FIRMA_DATOS", "/datos"));
        boolean pruebas = Boolean.parseBoolean(env("SGDI_FIRMA_PRUEBAS", "false"));
        Path politica = env("SGDI_FIRMA_POLITICA", "").isBlank() ? null : Path.of(env("SGDI_FIRMA_POLITICA", ""));

        PkiPruebas pki = null;
        if (pruebas) {
            pki = new PkiPruebas(datos.resolve("pki-pruebas"), env("SGDI_FIRMA_URL_PKI", "http://firma:" + puerto), env("SGDI_FIRMA_PRUEBAS_CLAVE", "pruebas").toCharArray());
            pki.preparar();
            // La PKI de pruebas publica sus CRL, OCSP y emisores en este mismo servicio: destino permitido solo en pruebas.
            HostsPermitidos.agregarDeUrl(env("SGDI_FIRMA_URL_PKI", "http://firma:" + puerto));
            System.out.println("[firma] MODO PRUEBAS: PKI de pruebas en " + pki.carpeta() + ". NO usar en producción.");
        }
        Motor motor = new Motor(Path.of(env("SGDI_FIRMA_ANCLAS", datos.resolve("anclas").toString())), pki,
                env("SGDI_FIRMA_TSA_URL", ""), Integer.parseInt(env("SGDI_FIRMA_RESERVA", "40000")));
        System.out.println("[firma] anclas de confianza: " + motor.estado().get("anclas"));

        HttpServer srv = HttpServer.create(new InetSocketAddress(puerto), 0);
        srv.setExecutor(Executors.newFixedThreadPool(Integer.parseInt(env("SGDI_FIRMA_HILOS", "8"))));
        srv.createContext("/salud", x -> responder(x, 200, Map.of("estado", "ok")));
        final PkiPruebas pkiFinal = pki;
        if (pki != null) srv.createContext("/pki/", x -> servirPki(x, pkiFinal));
        srv.createContext("/estado", x -> protegido(x, clave, j -> motor.estado()));
        srv.createContext("/firma/preparar", x -> protegido(x, clave, j -> motor.preparar(texto(j, "formato"), b64(j, "documento"), b64(j, "certificado"), lista(j, "cadena"),
                j.path("fechaFirma").asLong(), texto(j, "motivo"), texto(j, "lugar"), texto(j, "nombre"))));
        srv.createContext("/firma/completar", x -> protegido(x, clave, j -> motor.completar(texto(j, "formato"), b64(j, "documento"), b64(j, "certificado"), lista(j, "cadena"),
                j.path("fechaFirma").asLong(), texto(j, "motivo"), texto(j, "lugar"), texto(j, "nombre"), b64(j, "valorFirma"))));
        srv.createContext("/firma/extender", x -> protegido(x, clave, j -> motor.extender(texto(j, "formato"), b64(j, "documento"))));
        srv.createContext("/validar", x -> protegido(x, clave, j -> motor.validar(b64(j, "documento"), politica, j.path("completa").asBoolean(true))));
        srv.createContext("/certificado/validar", x -> protegido(x, clave, j -> motor.validarCertificado(b64(j, "certificado"), lista(j, "cadena"))));
        if (pkiFinal != null) {
            // Proveedor CSC simulado (firma remota) solo en modo pruebas.
            new CscPruebas(pkiFinal, env("SGDI_FIRMA_PRUEBAS_CLAVE", "pruebas").toCharArray(), env("SGDI_FIRMA_CSC_CLIENTE", "sgdi"), env("SGDI_FIRMA_CSC_SECRETO", "secreto-csc-de-pruebas")).registrar(srv);
            System.out.println("[firma] proveedor CSC de PRUEBAS en /csc/v2 (OTP 123456).");
        }
        srv.start();
        System.out.println("[firma] escuchando en el puerto " + puerto);
        // Calentamiento: la primera validación carga y compila buena parte de DSS y PDFBox (varios segundos); se hace ahora con
        // un PDF mínimo sin firmas, en segundo plano, para que no la pague la primera persona que sube un archivo.
        Thread calentar = new Thread(() -> {
            try { motor.validar(PDF_MINIMO.getBytes(StandardCharsets.US_ASCII), null, false); System.out.println("[firma] listo (calentamiento hecho)."); }
            catch (Exception e) { System.out.println("[firma] calentamiento omitido: " + e.getMessage()); }
        }, "calentamiento");
        calentar.setDaemon(true);
        calentar.start();
    }

    interface Operacion { Object ejecutar(JsonNode j) throws Exception; }

    private static final String PDF_MINIMO = String.join(String.valueOf((char) 10), "%PDF-1.4",
            "1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj", "2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj",
            "3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>endobj", "trailer<</Root 1 0 R>>", "%%EOF");

    private static void protegido(HttpExchange x, String clave, Operacion op) throws IOException {
        try {
            String enviada = x.getRequestHeaders().getFirst("X-Clave-Servicio");
            if (enviada == null || !MessageDigest.isEqual(enviada.getBytes(StandardCharsets.UTF_8), clave.getBytes(StandardCharsets.UTF_8))) {
                responder(x, 401, Map.of("error", "Clave de servicio inválida."));
                return;
            }
            if (!"POST".equals(x.getRequestMethod()) && !x.getRequestURI().getPath().equals("/estado")) { responder(x, 405, Map.of("error", "Use POST.")); return; }
            JsonNode j;
            try (InputStream in = x.getRequestBody()) {
                byte[] cuerpo = in.readNBytes(MAXIMO + 1);
                if (cuerpo.length > MAXIMO) { responder(x, 413, Map.of("error", "El documento es demasiado grande.")); return; }
                j = cuerpo.length == 0 ? JSON.createObjectNode() : JSON.readTree(cuerpo);
            }
            responder(x, 200, op.ejecutar(j));
        } catch (Motor.ErrorServicio e) {
            responder(x, e.estado, Map.of("error", e.getMessage()));
        } catch (IllegalArgumentException e) {
            responder(x, 400, Map.of("error", e.getMessage() == null ? "Solicitud inválida." : e.getMessage()));
        } catch (Throwable e) {
            // Los errores de DSS (revocación desconocida, cadena incompleta, TSA caída) llegan aquí: se informan sin datos sensibles.
            System.err.println("[firma] " + x.getRequestURI().getPath() + ": " + e);
            responder(x, 422, Map.of("error", mensaje(e)));
        }
    }

    private static String mensaje(Throwable e) {
        Throwable t = e;
        while (t.getCause() != null && t.getCause() != t) t = t.getCause();
        String m = t.getMessage() == null ? t.getClass().getSimpleName() : t.getMessage();
        return m.length() > 400 ? m.substring(0, 400) : m;
    }

    private static void servirPki(HttpExchange x, PkiPruebas pki) throws IOException {
        String nombre = x.getRequestURI().getPath().substring("/pki/".length());
        if (!List.of("raiz.cer", "ca.cer", "tsa.cer", "raiz.crl", "ca.crl").contains(nombre)) { x.sendResponseHeaders(404, -1); x.close(); return; }
        byte[] b = Files.readAllBytes(pki.carpeta().resolve(nombre));
        x.getResponseHeaders().set("Content-Type", nombre.endsWith(".crl") ? "application/pkix-crl" : "application/pkix-cert");
        x.sendResponseHeaders(200, b.length);
        try (OutputStream o = x.getResponseBody()) { o.write(b); }
    }

    private static void responder(HttpExchange x, int estado, Object cuerpo) throws IOException {
        byte[] b = JSON.writeValueAsBytes(cuerpo);
        x.getResponseHeaders().set("Content-Type", "application/json; charset=utf-8");
        x.sendResponseHeaders(estado, b.length);
        try (OutputStream o = x.getResponseBody()) { o.write(b); }
    }

    private static byte[] b64(JsonNode j, String campo) {
        String v = j.path(campo).asText("");
        if (v.isEmpty()) throw new IllegalArgumentException("Falta «" + campo + "».");
        return Base64.getDecoder().decode(v);
    }

    private static List<byte[]> lista(JsonNode j, String campo) {
        List<byte[]> l = new ArrayList<>();
        for (JsonNode n : j.path(campo)) l.add(Base64.getDecoder().decode(n.asText()));
        return l;
    }

    private static String texto(JsonNode j, String campo) { return j.hasNonNull(campo) ? j.get(campo).asText() : null; }
    private static String env(String n, String d) { String v = System.getenv(n); return v == null || v.isBlank() ? d : v; }
}
