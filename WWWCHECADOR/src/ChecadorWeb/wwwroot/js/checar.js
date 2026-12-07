(function () {
    'use strict';

    var form = document.getElementById('checarForm');
    if (!form) { return; }

    var video = document.getElementById('checarVideo');
    var canvas = document.getElementById('checarCanvas');
    var aviso = document.getElementById('checarAviso');
    var boton = document.getElementById('checarBoton');
    var campoId = document.getElementById('checarId');
    var campoPin = document.getElementById('checarPin');
    var resultado = document.getElementById('checarResultado');
    var token = form.querySelector('input[name="__RequestVerificationToken"]');

    var MAX_ANCHO = 640;
    var CALIDAD_JPEG = 0.8;
    var SEGUNDOS_RESULTADO = 10;

    var stream = null;
    var enviando = false;
    var temporizador = null;

    function mostrarAviso(texto, clase) {
        aviso.className = 'alert alert-' + clase;
        aviso.textContent = texto;
        aviso.classList.remove('d-none');
    }

    function limpiarResultado() {
        if (temporizador) { clearTimeout(temporizador); temporizador = null; }
        resultado.className = 'mt-3 d-none';
        resultado.textContent = '';
    }

    function mostrarResultado(r) {
        limpiarResultado();
        resultado.className = 'mt-3 alert alert-' + (r.exitoso ? 'success' : 'danger');
        if (r.exitoso && r.tipo) {
            var titulo = document.createElement('div');
            titulo.className = 'fw-semibold fs-5';
            titulo.textContent = r.tipo;
            var detalle = document.createElement('div');
            detalle.textContent = [r.nombre, r.hora].filter(Boolean).join(' · ');
            resultado.appendChild(titulo);
            resultado.appendChild(detalle);
        } else {
            resultado.textContent = r.mensaje || (r.exitoso ? 'Marcaje registrado.' : 'No fue posible registrar el marcaje.');
        }
        if (r.exitoso) {
            temporizador = setTimeout(limpiarResultado, SEGUNDOS_RESULTADO * 1000);
        }
    }

    function mensajeCamara(error) {
        if (!window.isSecureContext) { return 'La cámara solo está disponible en una conexión segura (HTTPS).'; }
        switch (error && error.name) {
            case 'NotAllowedError':
            case 'SecurityError':
                return 'Permita el acceso a la cámara en el navegador para poder registrar su marcaje.';
            case 'NotFoundError':
            case 'OverconstrainedError':
                return 'No se encontró una cámara disponible en este equipo.';
            case 'NotReadableError':
                return 'La cámara está siendo utilizada por otra aplicación.';
            default:
                return 'No fue posible acceder a la cámara.';
        }
    }

    function iniciarCamara() {
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
            mostrarAviso(mensajeCamara(null), 'danger');
            return;
        }
        navigator.mediaDevices.getUserMedia({
            video: { facingMode: 'user', width: { ideal: 640 }, height: { ideal: 480 } },
            audio: false
        }).then(function (s) {
            stream = s;
            video.srcObject = s;
            return video.play();
        }).then(function () {
            aviso.classList.add('d-none');
            boton.disabled = false;
        }).catch(function (error) {
            mostrarAviso(mensajeCamara(error), 'danger');
        });
    }

    function capturarFoto() {
        var anchoOrigen = video.videoWidth;
        var altoOrigen = video.videoHeight;
        if (!anchoOrigen || !altoOrigen) { return null; }
        var escala = Math.min(1, MAX_ANCHO / anchoOrigen);
        canvas.width = Math.round(anchoOrigen * escala);
        canvas.height = Math.round(altoOrigen * escala);
        canvas.getContext('2d').drawImage(video, 0, 0, canvas.width, canvas.height);
        var url = canvas.toDataURL('image/jpeg', CALIDAD_JPEG);
        return url.substring(url.indexOf(',') + 1);
    }

    function establecerEnvio(activo) {
        enviando = activo;
        boton.disabled = activo || !stream;
        boton.textContent = activo ? 'Registrando…' : 'Registrar';
    }

    form.addEventListener('submit', function (e) {
        e.preventDefault();
        // site.js marca cualquier formulario como "enviando" en el evento submit; este flujo usa fetch.
        e.stopPropagation();
        if (enviando) { return; }

        var id = campoId.value.trim();
        var pin = campoPin.value.trim();
        if (!/^\d{1,9}$/.test(id) || Number(id) < 1) {
            mostrarResultado({ exitoso: false, mensaje: 'Capture un ID de trabajador válido.' });
            campoId.focus();
            return;
        }
        if (!/^\d{1,9}$/.test(pin)) {
            mostrarResultado({ exitoso: false, mensaje: 'Capture su PIN (solo números).' });
            campoPin.focus();
            return;
        }
        var foto = capturarFoto();
        if (!foto) {
            mostrarResultado({ exitoso: false, mensaje: 'La cámara aún no está lista. Intente de nuevo.' });
            return;
        }

        limpiarResultado();
        establecerEnvio(true);
        fetch(form.getAttribute('action') || window.location.pathname + '?handler=Marcar', {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/json',
                'RequestVerificationToken': token ? token.value : ''
            },
            body: JSON.stringify({ idTrabajador: Number(id), pin: pin, fotoBase64: foto })
        }).then(function (resp) {
            if (resp.status === 429) {
                return { exitoso: false, mensaje: 'Demasiadas solicitudes. Espere un momento e intente de nuevo.' };
            }
            return resp.json().catch(function () {
                return { exitoso: false, mensaje: 'No fue posible registrar el marcaje. Actualice la página e intente de nuevo.' };
            });
        }).catch(function () {
            return { exitoso: false, mensaje: 'No hay conexión con el servidor. Intente de nuevo.' };
        }).then(function (r) {
            mostrarResultado(r);
            if (r.exitoso) { campoId.value = ''; }
            campoPin.value = '';
            establecerEnvio(false);
            (r.exitoso ? campoId : campoPin).focus();
        });
    });

    window.addEventListener('pagehide', function () {
        if (stream) { stream.getTracks().forEach(function (t) { t.stop(); }); }
    });

    iniciarCamara();
})();
