const savedSession = JSON.parse(localStorage.getItem('labreserve-session') || 'null');
const state = {
  role: savedSession?.id || null,
  user: savedSession,
  equipment: [],
  bookings: [],
  certificates: []
};

const roleNames = {
  'student-1': 'Talaba',
  'lab-1': 'Laborant',
  'head-1': 'Kafedra mudiri',
  Student: 'Talaba',
  LabAssistant: 'Laborant',
  DepartmentHead: 'Kafedra mudiri'
};
const statusNames = { Pending: 'Kutilmoqda', Approved: 'Tasdiqlangan', CheckedOut: 'Berildi', Completed: 'Yakunlangan', Cancelled: 'Bekor qilingan', Rejected: 'Rad etilgan' };

async function api(path, options = {}) {
  const response = await fetch(path, {
    ...options,
    headers: { 'X-User-Id': state.role, 'Content-Type': 'application/json', ...(options.headers || {}) }
  });
  const data = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(data.message || 'Xatolik yuz berdi');
  return data;
}

async function loadData() {
  if (!state.role) return;
  try {
    const [equipment, bookings, certificates] = await Promise.all([
      api('/api/equipment'),
      api('/api/bookings'),
      api('/api/certificates')
    ]);
    state.equipment = equipment;
    state.bookings = bookings;
    state.certificates = certificates;
    render();
  } catch (error) {
    showToast(error.message);
  }
}

function equipmentIcon() {
  return '<svg viewBox="0 0 24 24"><path d="M14.5 4.5 19 9l-9.5 9.5a2.12 2.12 0 0 1-3 0l-1-1a2.12 2.12 0 0 1 0-3zM12 7l5 5M5 21h14"/></svg>';
}

function render() {
  const certificate = state.certificates.find(x => x.studentId === state.role);
  const valid = certificate?.isCurrentlyValid;

  document.getElementById('equipmentCount').textContent = state.equipment.length;
  document.getElementById('pendingCount').textContent = state.bookings.filter(x => x.status === 'Pending').length;
  document.getElementById('approvedCount').textContent = state.bookings.filter(x => x.status === 'Approved').length;
  document.getElementById('completedCount').textContent = state.bookings.filter(x => x.status === 'Completed').length;

  const notice = document.getElementById('certificateNotice');
  const noticeStatus = document.getElementById('certificateStatus');
  notice.style.background = valid ? '' : '#fff3f3';
  notice.style.borderColor = valid ? '' : '#f1d4d4';
  noticeStatus.textContent = valid ? 'Faol' : 'Nofaol';
  noticeStatus.className = `status-pill ${valid ? 'success' : 'danger'}`;
  document.getElementById('certificateNoticeText').textContent = valid
    ? `Muddati: ${formatDate(certificate.expiresAt)}`
    : 'Sertifikat faol emas yoki muddati tugagan';

  document.getElementById('equipmentPreview').innerHTML = state.equipment.slice(0, 3).map(item => `
    <div class="equipment-row"><div class="equipment-visual">${equipmentIcon()}</div><div><strong>${item.name}</strong><small>${item.inventoryNumber} · ${item.laboratory}</small></div><span class="availability">Mavjud</span></div>
  `).join('');

  document.getElementById('equipmentFull').innerHTML = state.equipment.map(item => `
    <article class="equipment-card"><span class="availability">Mavjud</span><div class="equipment-visual">${equipmentIcon()}</div><h3>${item.name}</h3><p><b>Inventar:</b> ${item.inventoryNumber}</p><p>${item.laboratory}</p></article>
  `).join('');

  renderBookings();
  renderCertificate(certificate);
  renderBookingOptions();
}

function renderBookings() {
  const sorted = [...state.bookings].sort((a, b) => new Date(b.createdAt) - new Date(a.createdAt));
  document.getElementById('bookingPreview').innerHTML = (sorted.slice(0, 4).map(item => {
    const equipment = state.equipment.find(x => x.id === item.equipmentId);
    return `<div class="booking-row"><div class="booking-main"><strong>${equipment?.name || 'Jihoz'}</strong><small>${formatShort(item.startAt)}</small></div><span class="booking-status ${item.status}">${statusNames[item.status]}</span></div>`;
  }).join('') || '<div class="booking-row"><small>Bandlovlar hali yo‘q</small></div>');

  document.getElementById('bookingTable').innerHTML = (sorted.map(item => {
    const equipment = state.equipment.find(x => x.id === item.equipmentId);
    let actions = '';
    if (state.user?.role === 'DepartmentHead' && item.status === 'Pending') {
      actions = `<button class="action-button accept" data-action="approve" data-id="${item.id}">Tasdiqlash</button><button class="action-button reject" data-action="reject" data-id="${item.id}">Rad etish</button>`;
    } else if (state.user?.role === 'LabAssistant' && item.status === 'Approved') {
      actions = `<button class="action-button accept" data-action="check-out" data-id="${item.id}">Jihozni berish</button>`;
    } else if (state.user?.role === 'LabAssistant' && item.status === 'CheckedOut') {
      actions = `<button class="action-button accept" data-action="complete" data-id="${item.id}">Qaytarishni tasdiqlash</button>`;
    } else if (item.status !== 'Completed' && item.status !== 'Cancelled' && item.status !== 'Rejected') {
      actions = `<button class="action-button reject" data-action="cancel" data-id="${item.id}">Bekor qilish</button>`;
    }
    return `<tr><td><strong>${equipment?.name || 'Jihoz'}</strong></td><td>${item.studentId === 'student-1' ? 'J. Sardor' : item.studentId}</td><td>${formatShort(item.startAt)}</td><td>${formatShort(item.endAt)}</td><td><span class="booking-status ${item.status}">${statusNames[item.status]}</span></td><td>${actions}</td></tr>`;
  }).join('') || '<tr><td colspan="6" style="text-align:center;color:#8b94a3">Bandlovlar topilmadi</td></tr>');
}

function renderCertificate(certificate) {
  const valid = certificate?.isCurrentlyValid;
  document.getElementById('certState').textContent = valid ? 'Faol' : 'Nofaol';
  document.getElementById('certInstruction').textContent = certificate?.safetyInstructionCompleted ? 'O‘tgan' : 'O‘tmagan';
  document.getElementById('certExpiry').textContent = certificate?.expiresAt ? formatDate(certificate.expiresAt) : '—';
  const actions = document.getElementById('certificateActions');
  if (state.user?.role === 'LabAssistant' || state.user?.role === 'DepartmentHead') {
    actions.innerHTML = `<button class="secondary-button" data-cert-action="expire">Muddatini tugatish</button> <button class="primary-button" data-cert-action="renew">Yangilash</button>`;
  } else {
    actions.innerHTML = '';
  }
}

function renderBookingOptions() {
  document.getElementById('bookingEquipment').innerHTML = state.equipment.map(x => `<option value="${x.id}">${x.name} — ${x.laboratory}</option>`).join('');
  const tomorrow = new Date(); tomorrow.setDate(tomorrow.getDate() + 1); tomorrow.setHours(9, 0, 0, 0);
  const end = new Date(tomorrow); end.setHours(11, 0, 0, 0);
  document.getElementById('bookingStart').innerHTML = localTimeOptions(tomorrow);
  document.getElementById('bookingEnd').innerHTML = localTimeOptions(end);
}

function localTimeOptions(date) {
  const value = new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0,16);
  return `<option value="${value}">${formatShort(value)}</option>`;
}

function formatDate(value) {
  return new Date(value).toLocaleDateString('uz-UZ', { day: '2-digit', month: 'long', year: 'numeric' });
}
function formatShort(value) {
  return new Date(value).toLocaleString('uz-UZ', { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit' });
}

function showToast(message) {
  const toast = document.getElementById('toast');
  toast.textContent = message;
  toast.classList.add('show');
  setTimeout(() => toast.classList.remove('show'), 2600);
}

function switchView(view) {
  document.querySelectorAll('.view').forEach(x => x.classList.remove('active'));
  document.getElementById(`${view}View`).classList.add('active');
  document.querySelectorAll('.nav-item').forEach(x => x.classList.toggle('active', x.dataset.view === view));
  document.getElementById('pageTitle').textContent = { dashboard:'Boshqaruv', equipment:'Jihozlar', bookings:'Bandlovlar', certificate:'Sertifikat' }[view];
}

document.querySelectorAll('.nav-item').forEach(button => button.addEventListener('click', () => switchView(button.dataset.view)));
document.querySelectorAll('[data-view-link]').forEach(button => button.addEventListener('click', () => switchView(button.dataset.viewLink)));

function applySession() {
  if (!state.user) {
    fetch('/api/auth/me', { credentials: 'same-origin' })
      .then(async response => {
        if (!response.ok) throw new Error();
        const data = await response.json();
        state.user = data.user;
        state.role = data.user.id;
        localStorage.setItem('labreserve-session', JSON.stringify(data.user));
        applySession();
      })
      .catch(() => {
        document.getElementById('authScreen').classList.add('open');
      });
    return;
  }

  document.getElementById('authScreen').classList.remove('open');
  document.getElementById('profileRole').textContent = roleNames[state.user.role] || roleNames[state.role] || state.user.role;
  document.getElementById('profileName').textContent = state.user.fullName;
  const initials = state.user.fullName.split(/\s+/).filter(Boolean).slice(0, 2).map(x => x[0]).join('').toUpperCase();
  document.getElementById('avatarText').textContent = initials || 'U';
  document.getElementById('newBookingBtn').style.display = state.user.role === 'Student' ? '' : 'none';
  document.getElementById('bookingSubtitle').textContent = state.user.role === 'Student'
    ? 'Sizning bandlovlaringiz'
    : state.user.role === 'DepartmentHead'
      ? 'Tasdiqlashga yuborilgan so‘rovlar'
      : 'Jihoz berish va qaytarish jarayonlari';
  loadData();
}

document.querySelectorAll('[data-auth-tab]').forEach(button => {
  button.addEventListener('click', () => {
    document.querySelectorAll('[data-auth-tab]').forEach(x => x.classList.toggle('active', x === button));
    document.querySelectorAll('.auth-form').forEach(x => x.classList.remove('active'));
    document.getElementById(button.dataset.authTab === 'register' ? 'registerForm' : 'loginForm').classList.add('active');
  });

  document.getElementById('googleLoginBtn').addEventListener('click', () => {
    window.location.assign('/api/auth/google');
  });
});

document.querySelectorAll('[data-demo]').forEach(button => {
  button.addEventListener('click', () => {
    const logins = { student:['student','student123'], lab:['lab','lab123'], head:['head','head123'] };
    const [username, password] = logins[button.dataset.demo];
    document.getElementById('loginUsername').value = username;
    document.getElementById('loginPassword').value = password;
  });
});

document.getElementById('loginForm').addEventListener('submit', async event => {
  event.preventDefault();
  try {
    const username = document.getElementById('loginUsername').value;
    const password = document.getElementById('loginPassword').value;
    let totpCode = null;

    const firstResponse = await fetch('/api/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ username, password })
    });
    let firstData = await firstResponse.json().catch(() => ({}));

    if (firstResponse.status === 401 && firstData.mfaRequired) {
      totpCode = prompt('Authenticator ilovasidagi 6 raqamli TOTP kodini kiriting:');
      if (!totpCode) return;
    } else if (!firstResponse.ok) {
      throw new Error(firstData.message || 'Kirish amalga oshmadi');
    }

    const data = totpCode
      ? await api(`/api/auth/login?totpCode=${encodeURIComponent(totpCode)}`, {
          method: 'POST',
          body: JSON.stringify({ username, password })
        })
      : firstData;
    state.user = data.user;
    state.role = data.user.id;
    localStorage.setItem('labreserve-session', JSON.stringify(data.user));
    applySession();
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('registerForm').addEventListener('submit', async event => {
  event.preventDefault();
  try {
    await api('/api/auth/register', {
      method: 'POST',
      body: JSON.stringify({
        fullName: document.getElementById('registerFullName').value,
        username: document.getElementById('registerUsername').value,
        password: document.getElementById('registerPassword').value,
        role: 0
      })
    });
    showToast('Ro‘yxatdan o‘tish muvaffaqiyatli. Endi kiring.');
    document.querySelector('[data-auth-tab="login"]').click();
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('passwordResetBtn').addEventListener('click', async () => {
  const username = prompt('Parol tiklanadigan login:');
  if (!username) return;
  try {
    const data = await api('/api/auth/password/reset-request', {
      method: 'POST',
      body: JSON.stringify({ username })
    });
    showToast(data.message);
    if (!data.resetToken) return;

    const newPassword = prompt('Yangi parolni kiriting (kamida 8 belgi):');
    if (!newPassword) return;
    await api('/api/auth/password/reset-confirm', {
      method: 'POST',
      body: JSON.stringify({ token: data.resetToken, newPassword })
    });
    showToast('Parol tiklandi');
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('setup2faBtn').addEventListener('click', async () => {
  try {
    const setup = await api('/api/auth/2fa/setup', { method: 'POST', body: '{}' });
    alert(`Authenticator ilovasiga qo‘shing:\nSecret: ${setup.secret}\n\nQR uchun otpauth URI:\n${setup.otpauthUri}`);
    const code = prompt('Authenticator ilovasidagi 6 raqamli kod:');
    if (!code) return;
    await api('/api/auth/2fa/verify', {
      method: 'POST',
      body: JSON.stringify({ code })
    });
    showToast('TOTP 2FA yoqildi');
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('logoutBtn').addEventListener('click', () => {
  localStorage.removeItem('labreserve-session');
  fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin' }).catch(() => {});
  state.role = null;
  state.user = null;
  applySession();
});

document.getElementById('refreshBtn').addEventListener('click', loadData);

const modal = document.getElementById('bookingModal');
document.getElementById('newBookingBtn').addEventListener('click', () => modal.classList.add('open'));
document.getElementById('closeModal').addEventListener('click', () => modal.classList.remove('open'));
document.getElementById('cancelModal').addEventListener('click', () => modal.classList.remove('open'));

document.getElementById('bookingForm').addEventListener('submit', async event => {
  event.preventEventDefault?.();
  event.preventDefault();
  try {
    const equipmentId = document.getElementById('bookingEquipment').value;
    const startAt = new Date(document.getElementById('bookingStart').value).toISOString();
    const endAt = new Date(document.getElementById('bookingEnd').value).toISOString();
    await api(`/api/bookings?equipmentId=${equipmentId}`, { method:'POST', body:JSON.stringify({ startAt, endAt }) });
    modal.classList.remove('open');
    showToast('Bandlov muvaffaqiyatli yaratildi');
    await loadData();
  } catch (error) { showToast(error.message); }
});

document.getElementById('bookingTable').addEventListener('click', async event => {
  const button = event.target.closest('[data-action]');
  if (!button) return;
  try {
    const action = button.dataset.action;
    if (action === 'reject') {
      const reason = prompt('Rad etish sababi:', 'Jihoz hozirda mavjud emas');
      if (reason === null) return;
      await api(`/api/bookings/${button.dataset.id}/reject`, { method:'PATCH', body:JSON.stringify({ reason }) });
    } else {
      await api(`/api/bookings/${button.dataset.id}/${action}`, { method:'PATCH' });
    }
    showToast('Amal bajarildi');
    await loadData();
  } catch (error) { showToast(error.message); }
});

document.getElementById('certificateActions').addEventListener('click', async event => {
  const button = event.target.closest('[data-cert-action]');
  if (!button) return;
  try {
    if (button.dataset.certAction === 'expire') {
      await api('/api/students/student-1/certificate/expire', { method:'POST', body:'{}' });
      showToast('Sertifikat muddati tugatildi');
    } else {
      const expiresAt = new Date();
      expiresAt.setMonth(expiresAt.getMonth() + 6);
      await api('/api/students/student-1/certificate/renew', { method:'POST', body:JSON.stringify({ expiresAt: expiresAt.toISOString(), safetyInstructionCompleted:true }) });
      showToast('Sertifikat yangilandi');
    }
    await loadData();
  } catch (error) { showToast(error.message); }
});

document.getElementById('todayLabel').textContent = new Date().toLocaleDateString('uz-UZ', { weekday:'long', day:'numeric', month:'long', year:'numeric' });
const oauthParams = new URLSearchParams(window.location.search);
if (oauthParams.has('oauth_error')) {
  showToast('Google orqali kirishda xatolik: ' + oauthParams.get('oauth_error'));
}
if (oauthParams.has('oauth')) {
  window.history.replaceState({}, document.title, '/');
}
applySession();
