package sgdi.firma;

import java.io.ByteArrayOutputStream;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.net.URLDecoder;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.security.KeyStore;
import java.security.PrivateKey;
import java.security.SecureRandom;
import java.security.Signature;
import java.security.cert.Certificate;
import java.util.ArrayList;
import java.util.Base64;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;

/**
 * Proveedor de firma remota SIMULADO (API CSC v2) para desarrollar y probar sin un proveedor real. Solo existe en modo
 * pruebas y firma con los certificados de PRUEBAS. En un proveedor real las llaves viven en su HSM y es él quien pide el
 * PIN u OTP en su propia página; SGDI nunca los ve. OTP de pruebas: 123456.
 */
final class CscPruebas {
    private static final ObjectMapper JSON = new ObjectMapper();
    private static final String OTP = "123456";
    private static final byte[] PREFIJO_SHA256 = { 0x30, 0x31, 0x30, 0x0d, 0x06, 0x09, 0x60, (byte) 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20 };

    private record Credencial(PrivateKey clave, List<byte[]> cadena) { }
    private record Concesion(String alcance, String persona, String credencial, List<String> hashes, long vence) { }

    private final Map<String, Credencial> credenciales = new LinkedHashMap<>();
    private final Map<String, Concesion> codigos = new ConcurrentHashMap<>();
    private final Map<String, Concesion> tokens = new ConcurrentHashMap<>();
    private final SecureRandom azar = new SecureRandom();
    private final String clienteId;
    private final String clienteSecreto;

    CscPruebas(PkiPruebas pki, char[] clave, String clienteId, String clienteSecreto) throws Exception {
        this.clienteId = clienteId;
        this.clienteSecreto = clienteSecreto;
        for (PkiPruebas.Persona p : PkiPruebas.PERSONAS) {
            Path archivo = pki.carpeta().resolve("personas").resolve(p.archivo() + "-firma.p12");
            KeyStore ks = KeyStore.getInstance("PKCS12");
            try (var in = new FileInputStream(archivo.toFile())) { ks.load(in, clave); }
            List<byte[]> cadena = new ArrayList<>();
            for (Certificate c : ks.getCertificateChain(p.archivo())) cadena.add(c.getEncoded());
            credenciales.put(p.archivo() + "-firma", new Credencial((PrivateKey) ks.getKey(p.archivo(), clave), cadena));
        }
    }

    void registrar(HttpServer srv) {
        srv.createContext("/csc/v2/info", x -> json(x, 200, Map.of("specs", "2.0.0", "name", "Proveedor CSC de PRUEBAS (SGDI)", "authType", List.of("oauth2code"),
                "methods", List.of("credentials/list", "credentials/info", "signatures/signHash"))));
        srv.createContext("/csc/v2/oauth2/authorize", this::autorizar);
        srv.createContext("/csc/v2/oauth2/token", this::token);
        srv.createContext("/csc/v2/credentials/list", x -> conToken(x, "service", (c, j) -> Map.of("credentialIDs", List.of(c.persona() + "-firma"))));
        srv.createContext("/csc/v2/credentials/info", x -> conToken(x, "service", (c, j) -> {
            Credencial cr = credenciales.get(j.path("credentialID").asText());
            if (cr == null || !j.path("credentialID").asText().startsWith(c.persona())) throw new IllegalArgumentException("credentialID inválido");
            return Map.of("key", Map.of("status", "enabled", "algo", List.of("1.2.840.113549.1.1.1"), "len", 2048),
                    "cert", Map.of("status", "valid", "certificates", cr.cadena().stream().map(b -> Base64.getEncoder().encodeToString(b)).toList()),
                    "authMode", "oauth2code", "multisign", 50);
        }));
        srv.createContext("/csc/v2/signatures/signHash", x -> conToken(x, "credential", (c, j) -> {
            if (!c.credencial().equals(j.path("credentialID").asText())) throw new IllegalArgumentException("La autorización no es para esta credencial.");
            if (!"1.2.840.113549.1.1.11".equals(j.path("signAlgo").asText())) throw new IllegalArgumentException("signAlgo no admitido.");
            List<String> firmas = new ArrayList<>();
            for (JsonNode h : j.path("hashes")) {
                // Solo los hashes que la persona autorizó en la página del proveedor.
                if (!c.hashes().contains(h.asText())) throw new IllegalArgumentException("Hash no autorizado.");
                byte[] hash = Base64.getDecoder().decode(h.asText());
                byte[] digestInfo = new byte[PREFIJO_SHA256.length + hash.length];
                System.arraycopy(PREFIJO_SHA256, 0, digestInfo, 0, PREFIJO_SHA256.length);
                System.arraycopy(hash, 0, digestInfo, PREFIJO_SHA256.length, hash.length);
                Signature s = Signature.getInstance("NONEwithRSA");
                s.initSign(credenciales.get(c.credencial()).clave());
                s.update(digestInfo);
                firmas.add(Base64.getEncoder().encodeToString(s.sign()));
            }
            tokens.values().remove(c); // el SAD es de un solo uso
            return Map.of("signatures", firmas);
        }));
    }

    /** Página del PROVEEDOR: elige la persona (alcance service) o pide el OTP para autorizar las firmas (alcance credential). */
    private void autorizar(HttpExchange x) throws IOException {
        Map<String, String> q = parametros(x.getRequestURI().getRawQuery());
        if ("POST".equals(x.getRequestMethod())) q.putAll(parametros(new String(x.getRequestBody().readAllBytes(), StandardCharsets.UTF_8)));
        if (!clienteId.equals(q.get("client_id"))) { html(x, 400, "<p>client_id desconocido</p>"); return; }
        String alcance = q.getOrDefault("scope", "service");
        if ("POST".equals(x.getRequestMethod())) {
            if ("credential".equals(alcance) && !OTP.equals(q.get("otp"))) { html(x, 200, formulario(q, "OTP incorrecto.")); return; }
            String persona = "credential".equals(alcance) ? q.get("credentialID").replace("-firma", "") : q.get("persona");
            // Huellas autorizadas, normalizadas a base64 estándar (llegan en base64url).
            List<String> hashes = q.containsKey("hash") ? java.util.Arrays.stream(q.get("hash").split(",")).map(h -> Base64.getEncoder().encodeToString(Base64.getUrlDecoder().decode(h))).toList() : List.of();
            String codigo = aleatorio();
            codigos.put(codigo, new Concesion(alcance, persona, q.get("credentialID"), hashes, System.currentTimeMillis() + 120_000));
            String destino = q.get("redirect_uri") + (q.get("redirect_uri").contains("?") ? "&" : "?") + "code=" + codigo + "&state=" + URLEncoder.encode(q.getOrDefault("state", ""), StandardCharsets.UTF_8);
            x.getResponseHeaders().set("Location", destino);
            x.sendResponseHeaders(302, -1);
            x.close();
            return;
        }
        html(x, 200, formulario(q, null));
    }

    private String formulario(Map<String, String> q, String error) {
        StringBuilder campos = new StringBuilder();
        for (var e : q.entrySet()) if (!e.getKey().equals("otp") && !e.getKey().equals("persona"))
            campos.append("<input type=hidden name='").append(e.getKey()).append("' value='").append(esc(e.getValue())).append("'>");
        boolean credencial = "credential".equals(q.getOrDefault("scope", "service"));
        String cuerpo = credencial
                ? "<p>Autorizar <b>" + esc(q.getOrDefault("numSignatures", "1")) + "</b> firma(s) con la credencial <b>" + esc(q.get("credentialID")) + "</b>.</p>"
                  + "<label>Código OTP <input name=otp autocomplete=one-time-code></label>"
                : "<label>Persona <select name=persona>" + credenciales.keySet().stream().map(k -> k.replace("-firma", ""))
                    .map(p -> "<option value='" + p + "'>" + p + "</option>").reduce("", String::concat) + "</select></label>";
        return "<!doctype html><meta charset=utf-8><title>Proveedor CSC de pruebas</title><body style='font-family:sans-serif;max-width:480px;margin:3rem auto'>"
                + "<h1>Proveedor de firma remota — PRUEBAS</h1>" + (error == null ? "" : "<p style=color:red>" + error + "</p>")
                + "<form method=post>" + campos + cuerpo + " <button type=submit>Autorizar</button></form></body>";
    }

    private void token(HttpExchange x) throws IOException {
        Map<String, String> q = parametros(new String(x.getRequestBody().readAllBytes(), StandardCharsets.UTF_8));
        if (!clienteId.equals(q.get("client_id")) || !clienteSecreto.equals(q.get("client_secret"))) { json(x, 401, Map.of("error", "invalid_client")); return; }
        Concesion c = codigos.remove(q.getOrDefault("code", ""));
        if (c == null || c.vence() < System.currentTimeMillis()) { json(x, 400, Map.of("error", "invalid_grant")); return; }
        String t = aleatorio();
        tokens.put(t, new Concesion(c.alcance(), c.persona(), c.credencial(), c.hashes(), System.currentTimeMillis() + 300_000));
        json(x, 200, Map.of("access_token", t, "token_type", "Bearer", "expires_in", 300));
    }

    interface Operacion { Object ejecutar(Concesion c, JsonNode j) throws Exception; }

    private void conToken(HttpExchange x, String alcance, Operacion op) throws IOException {
        String a = x.getRequestHeaders().getFirst("Authorization");
        Concesion c = a != null && a.startsWith("Bearer ") ? tokens.get(a.substring(7)) : null;
        if (c == null || c.vence() < System.currentTimeMillis() || !alcance.equals(c.alcance())) { json(x, 401, Map.of("error", "invalid_token")); return; }
        try {
            JsonNode j = JSON.readTree(x.getRequestBody().readAllBytes());
            json(x, 200, op.ejecutar(c, j));
        } catch (Exception e) {
            json(x, 400, Map.of("error", "invalid_request", "error_description", String.valueOf(e.getMessage())));
        }
    }

    private String aleatorio() { byte[] b = new byte[24]; azar.nextBytes(b); return Base64.getUrlEncoder().withoutPadding().encodeToString(b); }
    private static String esc(String s) { return s == null ? "" : s.replace("&", "&amp;").replace("<", "&lt;").replace("'", "&#39;").replace("\"", "&quot;"); }

    private static Map<String, String> parametros(String q) {
        Map<String, String> m = new HashMap<>();
        if (q == null || q.isBlank()) return m;
        for (String par : q.split("&")) {
            int i = par.indexOf('=');
            if (i < 0) continue;
            m.put(URLDecoder.decode(par.substring(0, i), StandardCharsets.UTF_8), URLDecoder.decode(par.substring(i + 1), StandardCharsets.UTF_8));
        }
        return m;
    }

    private static void json(HttpExchange x, int estado, Object cuerpo) throws IOException {
        byte[] b = JSON.writeValueAsBytes(cuerpo);
        x.getResponseHeaders().set("Content-Type", "application/json");
        x.sendResponseHeaders(estado, b.length);
        try (OutputStream o = x.getResponseBody()) { o.write(b); }
    }

    private static void html(HttpExchange x, int estado, String cuerpo) throws IOException {
        byte[] b = cuerpo.getBytes(StandardCharsets.UTF_8);
        x.getResponseHeaders().set("Content-Type", "text/html; charset=utf-8");
        x.getResponseHeaders().set("Content-Security-Policy", "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'");
        x.sendResponseHeaders(estado, b.length);
        try (OutputStream o = x.getResponseBody()) { o.write(b); }
    }

}
