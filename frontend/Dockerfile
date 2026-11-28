# Interfaz web del SGDI: compilación con Node y servicio estático con nginx sin privilegios.
FROM node:24-alpine AS compilar
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
RUN npx ng build --configuration production

FROM nginxinc/nginx-unprivileged:1.27-alpine AS final
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=compilar /app/dist/sgdi-web/browser /usr/share/nginx/html
EXPOSE 8080
