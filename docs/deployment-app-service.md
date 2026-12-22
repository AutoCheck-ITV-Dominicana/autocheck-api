# Despliegue académico en Azure App Service

El destino aprobado es [Azure Container Apps](deployment-container-apps.md). Mantener esta referencia durante la transición y confirmar el origen de Vercel antes de retirar el servicio anterior.

El 18 de diciembre de 2026 se creó el plan Linux B1 `asp-autocheck-prod` en East US 2 dentro de `rg-autocheck-prod` (Azure for Students). West US 2 volvió a rechazar B1 por cuota cero. La aplicación `autocheck-api-prod` usa App Service for Containers según RD-05 y RD-06.

- API pública: [salud](https://autocheck-api-prod.azurewebsites.net/health) y [preparación](https://autocheck-api-prod.azurewebsites.net/health/ready).
- Frontend: [AutoCheck en Vercel](https://autocheck-fe-chi.vercel.app).
- Imagen Linux amd64 del commit `e912131e058cc179df6cab61a13ace86d8d7a029`, etiqueta inmutable en `acrautocheckitvprod`. Digest `sha256:b28780f95521472c294088734e670fffc7149da01decee11f9e344b2cd1a893d`. Runtime .NET 10.0.16 verificado.
- HTTPS obligatorio, TLS mínimo 1.2, puerto 8080, Always On, `Workers__Enabled=true`, rol PostgreSQL de producción limitado, clave de firma importada en App Service y acceso al registro mediante identidad administrada con AcrPull.
- Se confirmaron HTTP 200 en ambos endpoints de salud, login Supabase real y respuesta local de asistencia. La prueba de preparación confirma que no hay migraciones EF pendientes. Las pruebas aisladas del candidato finalizaron con 246 correctas, 5 omitidas y 0 fallos.
- El frontend obtiene el JWT con la sesión BFF y debe esperar `realtime.setAuth(token)` antes del primer join privado. La corrección del PR frontend #14 verificó 183 pruebas unitarias, lint, tipado y build local. Una suscripción real autenticada con el token establecido previamente recibió el Broadcast privado tras HTTP 202. Los canales públicos y anónimos fueron rechazados.
- Gemini respondió HTTP 200 con salida válida en Azure (1,617 s y 1,289 s). Una comprobación posterior devolvió la contingencia HTTP 503 `SERVICIO_NO_DISPONIBLE` en 2,395 s. En la validación inicial se observaron errores PostgreSQL SQLSTATE 53300 y contingencias ligeramente superiores a tres segundos. El proveedor también respondió a una solicitud sintética directa en 0,943 s. PA-09 cuenta con evidencia alojada de éxito y contingencia dentro del presupuesto, aunque falta repetir la prueba bajo carga representativa. MongoDB Atlas quedó configurado y verificado desde el entorno SCM de App Service mediante una operación de ping autenticada de solo lectura. Se autorizaron las siete IP de salida del App Service y se eliminó el driver temporal de diagnóstico. PostgreSQL confirmó seis proyecciones históricas completadas, ninguna pendiente ni fallida. La emisión de una nueva proyección real permanece pendiente de la aceptación integral. También restan las pruebas de correo, emisión de un certificado firmado nuevo, QR y aceptación integral con los proveedores reales. La consulta autenticada de certificados devolvió HTTP 200 y la cuenta de prueba no tenía certificados emitidos para comprobar su descarga.

## Configuración administrativa Supabase Realtime (IC-03 / PA-03)

Se aplicó la siguiente transacción en AutoCheckBD desde el editor SQL administrativo. El esquema `autocheck` conserva su acceso privado. El cliente no tiene permisos de publicación ni acceso directo a las tablas de negocio. Supabase Realtime evalúa la política al unirse a un canal con JWT; la API sigue revalidando autorización y disponibilidad en cada solicitud REST.

```sql
begin;
create function autocheck.can_receive_availability(topic text)
returns boolean
language sql stable security definer
set search_path = ''
as $$
  select exists (
    select 1
    from autocheck."UserAccount" u
    join autocheck."AppSession" s on s."UserId" = u."Id"
    cross join autocheck."Center" c
    where u."AuthId" = auth.uid()
      and u."Active" and u."ArchivedAt" is null
      and not u."PasswordResetPending"
      and not s."Revoked" and s."SecurityVersion" = u."SessionVersion"
      and s."Id"::text = auth.jwt()->>'session_id'
      and s."LastActivity" > now() - interval '60 minutes'
      and c."Active" and topic = 'disponibilidad:' || c."Id"::text
  );
$$;
revoke all on function autocheck.can_receive_availability(text) from public, anon;
grant execute on function autocheck.can_receive_availability(text) to authenticated;
create policy autocheck_private_availability_read on realtime.messages
for select to authenticated
using (extension = 'broadcast' and autocheck.can_receive_availability(realtime.topic()));
commit;
```

El servicio Realtime permanece habilitado y `Allow public access` se desactivó. En Azure y Vercel habilitar respectivamente `Supabase__RealtimePrivate=true` y `NEXT_PUBLIC_SUPABASE_REALTIME_PRIVATE=true`. En producción, `AUTOCHECK_API_URL` apunta a la URL HTTPS de App Service.
