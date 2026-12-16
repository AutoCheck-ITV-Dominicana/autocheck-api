# Evaluación de Azure Container Apps para AutoCheck

## Decisión y trazabilidad

El 16 de diciembre de 2026 Azure for Students rechazó la creación de un plan Linux B1 en West US 2 por cuota cero. La solicitud de subir el límite a una instancia fue rechazada y el portal indicó que la suscripción no es elegible para ampliar esa cuota mediante soporte. La misma suscripción permitió crear el entorno `cae-autocheck-prod` con perfil Consumption en West US 2.

Se evalúa ejecutar el contenedor .NET 10 en Azure Container Apps con un perfil Consumption. El equipo debe registrar la aprobación del cambio de plataforma antes de declarar conformidad con RD-05. Ese requisito especifica Azure App Service for Containers. Azure Container Apps mantiene el hospedaje del backend en Microsoft Azure bajo RD-06 y el empaquetado Docker. El frontend sigue en Vercel y PostgreSQL, Auth y Realtime siguen en Supabase Cloud. Se conserva GitHub como fuente del equipo.

## Configuración propuesta

- Usar West US 2 para mantener la API cerca de AutoCheckBD, en `us-west-2`.
- Publicar la imagen Linux amd64 por SHA en Azure Container Registry. Configurar acceso de lectura por identidad administrada y dejar deshabilitado el usuario administrador del registro.
- Usar una réplica como mínimo y máximo para la primera validación con 0.5 vCPU y 1 GiB de memoria. Los procesos de fondo procesan el outbox y consolidan métricas incluso sin solicitudes HTTP. Subir recursos solo si las mediciones lo requieren.
- Configurar HTTPS, puerto interno 8080, comprobación de proceso en `/health` y comprobación de base y migraciones en `/health/ready`. Guardar credenciales del runtime en secretos de Container Apps, usando un rol PostgreSQL acotado y TLS verificado.
- Vincular `https://autocheck-fe-chi.vercel.app` como origen web y destino QR. Pasar a Vercel la URL estable de la API, después de verificar el candidato en la nube.
- El equipo autorizó AutoCheckBD, que también se usaba para desarrollo. La consulta de solo lectura confirmó las 15 migraciones de este candidato. Verificar el destino y disponer de respaldo antes de futuras migraciones. Mantener el pago simulado y los certificados en alcance académico.

## Estimación con créditos

La tarifa pública en West US 2 para una réplica de 0.5 vCPU y 1 GiB durante 30 días es aproximadamente **US$13.39** si todo el uso se factura como inactivo y **US$46.87** si todo se factura como activo, aplicando la franquicia mensual completa de Consumption a esta aplicación. Los procesos de fondo y las solicitudes pueden aumentar el tiempo activo. El registro ACR Basic cuesta aproximadamente US$5.00 por 30 días según la tarifa pública consultada. La transferencia, los registros y otros servicios se contabilizan aparte.

[Precios de Container Apps](https://azure.microsoft.com/en-us/pricing/details/container-apps/) · [Facturación activa e inactiva](https://learn.microsoft.com/azure/container-apps/billing) · [API de precios minoristas](https://learn.microsoft.com/rest/api/cost-management/retail-prices/azure-retail-prices) · [Cuotas de Container Apps](https://learn.microsoft.com/azure/container-apps/quotas)

## Resultado de la evaluación

Azure creó `autocheck-api-eval` con entrada interna, identidad administrada para ACR y la imagen del commit `6259130` fijada por digest. La réplica quedó lista con cero reinicios después de pasar las comprobaciones de proceso y de preparación. Esta última consulta AutoCheckBD y verifica que el modelo no tenga migraciones pendientes. Los consumidores del outbox estuvieron desactivados durante la evaluación.

Después de la comprobación se redujo el mínimo a cero y se mantuvo la entrada interna. Esta prueba verifica que el contenedor puede arrancar y conectarse a Supabase desde Azure. El lanzamiento público y la aceptación funcional siguen pendientes.

## Aceptación y reversión

Antes de asignar tráfico, verificar que la revisión está lista, PostgreSQL y el contrato de autenticación responden, y el outbox se procesa con la réplica activa. Probar los tres roles, pago sandbox, Realtime, correo, Gemini, PDF firmado y QR desde el frontend alojado. Ejecutar PA-01 a PA-13 y los umbrales de RS-08 con sus proveedores configurados. Conservar evidencia de la versión del contenedor y del entorno comprobado.

Para revertir la aplicación, reasignar tráfico a la revisión anterior compatible. Las migraciones aditivas siguen el procedimiento separado de respaldo y recuperación de PostgreSQL.

[Revisiones en Container Apps](https://learn.microsoft.com/azure/container-apps/revisions) · [Comprobaciones de salud](https://learn.microsoft.com/azure/container-apps/health-probes)
