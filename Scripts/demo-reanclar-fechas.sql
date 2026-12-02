/* ============================================================================
   demo-reanclar-fechas.sql

   Mueve las fechas de los datos de demostración para que el sistema se vea
   vivo HOY: citas en la agenda del día, cobros en el corte de caja y horarios
   médicos con disponibilidad hacia adelante.

   SOLO PARA BASES DE DESARROLLO Y DEMOSTRACIÓN.
   Nunca ejecutar contra la base de una clínica: reescribe fechas de citas,
   consultas, facturas y pagos, que son registros clínicos y contables reales.

   Se puede volver a ejecutar cuantas veces se quiera. Antes de cada demo,
   correrlo deja los datos anclados al día de hoy.

   NO toca: fechas de nacimiento, vencimientos de seguridad de los usuarios,
   ni las fechas de registro de los catálogos.
   ============================================================================ */

SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

-- ─────────────────────────────────────────────────────────────────────────
-- Fase 1. Corrimiento global
--
-- Todo lo transaccional se mueve en bloque para que el registro más reciente
-- quede hoy. Se ancla al máximo de TODAS las tablas, no solo al de citas: los
-- pagos llegan más lejos que las citas, y anclarse a las citas los mandaría
-- al futuro.
-- ─────────────────────────────────────────────────────────────────────────

DECLARE @maxTransaccional date = (
    SELECT MAX(f) FROM (
        SELECT MAX(CAST(CitaFechaInicio      AS date)) AS f FROM Citas
        UNION ALL SELECT MAX(CAST(PagoFecha            AS date)) FROM Pagos
        UNION ALL SELECT MAX(CAST(FacturaFecha         AS date)) FROM Facturas
        UNION ALL SELECT MAX(CAST(ConsultaFechaRegistro AS date)) FROM Consultas
        UNION ALL SELECT MAX(CAST(OrdenFecha           AS date)) FROM OrdenExamenes
        UNION ALL SELECT MAX(CAST(RecetaFechaEmision   AS date)) FROM Recetas
    ) x);

DECLARE @offset int = DATEDIFF(day, @maxTransaccional, CAST(GETDATE() AS date));

-- Solo hacia adelante. Si el script ya se ejecuto y dejo citas agendadas a
-- futuro, el maximo queda adelante de hoy y un corrimiento negativo
-- arrastraria todo el historial hacia atras en cada ejecucion.
IF @offset > 0
BEGIN
    UPDATE Citas SET
        CitaFechaInicio      = DATEADD(day, @offset, CitaFechaInicio),
        CitaFechafin         = DATEADD(day, @offset, CitaFechafin),
        CitaFechaCreada      = DATEADD(day, @offset, CitaFechaCreada),
        CitaFechaCancelacion = DATEADD(day, @offset, CitaFechaCancelacion);

    UPDATE Consultas     SET ConsultaFechaRegistro = DATEADD(day, @offset, ConsultaFechaRegistro);
    UPDATE Recetas       SET RecetaFechaEmision    = DATEADD(day, @offset, RecetaFechaEmision);

    UPDATE OrdenExamenes SET
        OrdenFecha     = DATEADD(day, @offset, OrdenFecha),
        ResultadoFecha = DATEADD(day, @offset, ResultadoFecha);

    UPDATE Facturas SET
        FacturaFecha         = DATEADD(day, @offset, FacturaFecha),
        FacturaFechaRegistro = DATEADD(day, @offset, FacturaFechaRegistro);

    UPDATE Pagos                 SET PagoFecha        = DATEADD(day, @offset, PagoFecha);
    UPDATE InventarioMovimientos SET MovimientoFecha  = DATEADD(day, @offset, MovimientoFecha);
    UPDATE Auditorias            SET AuditoriaFecha   = DATEADD(day, @offset, AuditoriaFecha);

    UPDATE FacturaDtes SET
        DteFechaRegistro      = DATEADD(day, @offset, DteFechaRegistro),
        DteFechaCertificacion = DATEADD(day, @offset, DteFechaCertificacion),
        DteFechaAnulacion     = DATEADD(day, @offset, DteFechaAnulacion);
END

-- ─────────────────────────────────────────────────────────────────────────
-- Fase 2. Horarios médicos hacia adelante
--
-- Son rangos de fecha y hora absolutos, no días de la semana. Si quedan en el
-- pasado no se puede agendar nada durante la demo, así que se corren para que
-- el primero empiece hoy y el resto se extienda hacia adelante.
-- ─────────────────────────────────────────────────────────────────────────

DECLARE @offsetHorarios int = DATEDIFF(
    day,
    (SELECT MIN(CAST(MedicoHorarioInicio AS date)) FROM HorarioMedicos),
    CAST(GETDATE() AS date));

IF @offsetHorarios IS NOT NULL AND @offsetHorarios <> 0
BEGIN
    UPDATE HorarioMedicos SET
        MedicoHorarioInicio = DATEADD(day, @offsetHorarios, MedicoHorarioInicio),
        MedicoHorarioFin    = DATEADD(day, @offsetHorarios, MedicoHorarioFin);
END

-- ─────────────────────────────────────────────────────────────────────────
-- Fase 3. Una agenda real para el día de hoy
--
-- El corrimiento global deja casi todo en el pasado reciente. Acá se traen
-- ocho citas al día de hoy, repartidas en horario de clínica y conservando su
-- estado: las atendidas temprano, las confirmadas y programadas después.
--
-- No se inventan estados. Mover una cita programada a "atendida" la dejaría
-- sin consulta asociada y rompería el enlace "Ver consulta".
--
-- El conjunto se elige por CitaId, no por "las más recientes": el CitaId no
-- cambia entre ejecuciones, así que volver a correr el script mueve las mismas
-- ocho citas en vez de ir amontonando más cada vez.
--
-- Cada cita arrastra su cadena (consulta, receta, órdenes, factura, pago) con
-- el mismo desplazamiento, para que el expediente siga siendo coherente.
-- ─────────────────────────────────────────────────────────────────────────

IF OBJECT_ID('tempdb..#hoy') IS NOT NULL DROP TABLE #hoy;

CREATE TABLE #hoy (CitaId int PRIMARY KEY, Orden int, DeltaMinutos int);

;WITH numeradas AS (
    SELECT
        CitaId,
        EstadoCita,
        ROW_NUMBER() OVER (PARTITION BY EstadoCita ORDER BY CitaId DESC) AS rn
    FROM Citas
),
seleccion AS (
    SELECT CitaId, EstadoCita
    FROM numeradas
    WHERE (EstadoCita = 4 AND rn <= 3)   -- atendida
       OR (EstadoCita = 2 AND rn <= 3)   -- confirmada
       OR (EstadoCita = 1 AND rn <= 2)   -- programada
)
INSERT INTO #hoy (CitaId, Orden, DeltaMinutos)
SELECT
    CitaId,
    ROW_NUMBER() OVER (
        -- Las atendidas primero (mañana), luego confirmadas y programadas.
        ORDER BY CASE EstadoCita WHEN 4 THEN 0 WHEN 2 THEN 1 ELSE 2 END, CitaId),
    0
FROM seleccion;

-- La hora nueva: 08:00 y de ahí cada hora. El delta va en minutos para que la
-- cadena de documentos conserve su separación original.
UPDATE h SET DeltaMinutos = DATEDIFF(
        minute,
        c.CitaFechaInicio,
        DATEADD(hour, 7 + h.Orden, CAST(CAST(GETDATE() AS date) AS datetime)))
FROM #hoy h
JOIN Citas c ON c.CitaId = h.CitaId;

UPDATE c SET
    c.CitaFechaInicio = DATEADD(minute, h.DeltaMinutos, c.CitaFechaInicio),
    c.CitaFechafin    = DATEADD(minute, h.DeltaMinutos, c.CitaFechafin)
FROM Citas c JOIN #hoy h ON h.CitaId = c.CitaId;

UPDATE co SET
    co.ConsultaFechaRegistro = DATEADD(minute, h.DeltaMinutos, co.ConsultaFechaRegistro)
FROM Consultas co JOIN #hoy h ON h.CitaId = co.CitaId;

UPDATE r SET
    r.RecetaFechaEmision = DATEADD(minute, h.DeltaMinutos, r.RecetaFechaEmision)
FROM Recetas r
JOIN Consultas co ON co.ConsultaId = r.ConsultaId
JOIN #hoy h ON h.CitaId = co.CitaId;

UPDATE o SET
    o.OrdenFecha     = DATEADD(minute, h.DeltaMinutos, o.OrdenFecha),
    o.ResultadoFecha = DATEADD(minute, h.DeltaMinutos, o.ResultadoFecha)
FROM OrdenExamenes o
JOIN Consultas co ON co.ConsultaId = o.ConsultaId
JOIN #hoy h ON h.CitaId = co.CitaId;

UPDATE f SET
    f.FacturaFecha         = DATEADD(minute, h.DeltaMinutos, f.FacturaFecha),
    f.FacturaFechaRegistro = DATEADD(minute, h.DeltaMinutos, f.FacturaFechaRegistro)
FROM Facturas f JOIN #hoy h ON h.CitaId = f.CitaId;

-- Esto es lo que hace que el corte de caja del día deje de mostrar Q 0.00.
UPDATE p SET
    p.PagoFecha = DATEADD(minute, h.DeltaMinutos, p.PagoFecha)
FROM Pagos p
JOIN Facturas f ON f.FacturaId = p.FacturaId
JOIN #hoy h ON h.CitaId = f.CitaId;

UPDATE d SET
    d.DteFechaRegistro      = DATEADD(minute, h.DeltaMinutos, d.DteFechaRegistro),
    d.DteFechaCertificacion = DATEADD(minute, h.DeltaMinutos, d.DteFechaCertificacion),
    d.DteFechaAnulacion     = DATEADD(minute, h.DeltaMinutos, d.DteFechaAnulacion)
FROM FacturaDtes d
JOIN Facturas f ON f.FacturaId = d.FacturaId
JOIN #hoy h ON h.CitaId = f.CitaId;

-- Ningún cobro puede quedar con fecha futura.
--
-- En los datos viejos hay facturas emitidas varios días después de su cita.
-- Al traer la cita a hoy, la cadena se desplaza con ella y esos documentos
-- caen más allá de hoy: una factura cobrada "la semana que viene". Cuando
-- pasa, el documento se reancla a la hora de su propia cita.
UPDATE f SET
    f.FacturaFecha         = DATEADD(minute, 45, c.CitaFechaInicio),
    f.FacturaFechaRegistro = DATEADD(minute, 45, c.CitaFechaInicio)
FROM Facturas f
JOIN #hoy h  ON h.CitaId = f.CitaId
JOIN Citas c ON c.CitaId = f.CitaId
WHERE f.FacturaFecha > GETDATE();

UPDATE p SET
    p.PagoFecha = DATEADD(minute, 50, c.CitaFechaInicio)
FROM Pagos p
JOIN Facturas f ON f.FacturaId = p.FacturaId
JOIN #hoy h     ON h.CitaId = f.CitaId
JOIN Citas c    ON c.CitaId = f.CitaId
WHERE p.PagoFecha > GETDATE();

UPDATE d SET
    d.DteFechaRegistro      = DATEADD(minute, 50, c.CitaFechaInicio),
    d.DteFechaCertificacion = CASE WHEN d.DteFechaCertificacion IS NULL THEN NULL
                                   ELSE DATEADD(minute, 50, c.CitaFechaInicio) END
FROM FacturaDtes d
JOIN Facturas f ON f.FacturaId = d.FacturaId
JOIN #hoy h     ON h.CitaId = f.CitaId
JOIN Citas c    ON c.CitaId = f.CitaId
WHERE d.DteFechaRegistro > GETDATE();

-- ─────────────────────────────────────────────────────────────────────────
-- Fase 4. Agenda hacia adelante
--
-- Una clínica real tiene citas agendadas para los próximos días. Se reparten
-- en días hábiles TODAS las citas que siguen programadas o confirmadas y que
-- no son las ocho de hoy, estén donde estén: así el script converge al mismo
-- resultado aunque se corra varias veces.
--
-- Las atendidas, canceladas y las que no asistieron NO se mueven: son
-- historial y deben quedarse donde están.
--
-- Las franjas salen de una tabla de días hábiles y horas, no de aritmética
-- sobre el número de fila: calcular el salto de fin de semana con un CASE
-- hacía que dos citas cayeran en la misma franja.
-- ─────────────────────────────────────────────────────────────────────────

IF OBJECT_ID('tempdb..#futuras') IS NOT NULL DROP TABLE #futuras;
IF OBJECT_ID('tempdb..#franjas') IS NOT NULL DROP TABLE #franjas;

CREATE TABLE #futuras (CitaId int PRIMARY KEY, Orden int);
CREATE TABLE #franjas (Slot int PRIMARY KEY, Momento datetime);

INSERT INTO #futuras (CitaId, Orden)
SELECT CitaId, ROW_NUMBER() OVER (ORDER BY CitaId)
FROM Citas
WHERE EstadoCita IN (1, 2)                       -- programada, confirmada
  AND CitaId NOT IN (SELECT CitaId FROM #hoy);

-- Días hábiles de los próximos 45 días, tres franjas por día. El día de la
-- semana se calcula contra el 1900-01-01, que fue lunes, para no depender de
-- SET DATEFIRST, que cambia según la configuración del servidor.
;WITH dias AS (
    SELECT CAST(DATEADD(day, 1, CAST(GETDATE() AS date)) AS date) AS d, 1 AS n
    UNION ALL
    SELECT CAST(DATEADD(day, 1, d) AS date), n + 1 FROM dias WHERE n < 45
),
habiles AS (
    SELECT d, ROW_NUMBER() OVER (ORDER BY d) AS dia
    FROM dias
    WHERE DATEDIFF(day, '19000101', d) % 7 NOT IN (5, 6)   -- sábado, domingo
)
INSERT INTO #franjas (Slot, Momento)
SELECT
    ROW_NUMBER() OVER (ORDER BY h.d, v.hora),
    DATEADD(hour, v.hora, CAST(h.d AS datetime))
FROM habiles h
CROSS JOIN (VALUES (9), (11), (15)) AS v(hora)
OPTION (MAXRECURSION 100);

UPDATE c SET
    c.CitaFechafin    = DATEADD(minute,
                                DATEDIFF(minute, c.CitaFechaInicio, c.CitaFechafin),
                                fr.Momento),
    c.CitaFechaInicio = fr.Momento
FROM Citas c
JOIN #futuras f  ON f.CitaId = c.CitaId
JOIN #franjas fr ON fr.Slot = f.Orden;

DROP TABLE #hoy;
DROP TABLE #futuras;
DROP TABLE #franjas;

COMMIT TRANSACTION;

-- ─────────────────────────────────────────────────────────────────────────
-- Resumen
-- ─────────────────────────────────────────────────────────────────────────

SELECT
    (SELECT COUNT(*) FROM Citas
      WHERE CAST(CitaFechaInicio AS date) = CAST(GETDATE() AS date))        AS CitasHoy,
    (SELECT COUNT(*) FROM Citas
      WHERE CAST(CitaFechaInicio AS date) = CAST(GETDATE() AS date)
        AND EstadoCita = 4)                                                 AS AtendidasHoy,
    (SELECT ISNULL(SUM(PagoMonto), 0) FROM Pagos
      WHERE PagoEstado = 1
        AND CAST(PagoFecha AS date) = CAST(GETDATE() AS date))              AS CobradoHoy,
    (SELECT COUNT(*) FROM HorarioMedicos
      WHERE MedicoHorarioInicio >= CAST(GETDATE() AS date))                 AS HorariosVigentes,
    (SELECT COUNT(*) FROM Citas WHERE CitaFechaInicio > GETDATE())          AS CitasFuturas,
    (SELECT COUNT(*) FROM Pagos WHERE PagoFecha > GETDATE())                AS PagosEnFuturo;
