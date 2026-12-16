const state = {
  user: null,
  equipment: [],
  bookings: [],
  certificates: [],
  users: [],
  audit: [],
  sessionTarget: null
};

const roleNames = {
  Student: 'Talaba',
  LabAssistant: 'Laborant',
  DepartmentHead: 'Kafedra mudiri'
};
const statusNames = { Pending: 'Kutilmoqda', Approved: 'Tasdiqlangan', CheckedOut: 'Berildi', Completed: 'Yakunlangan', Cancelled: 'Bekor qilingan', Rejected: 'Rad etilgan' };

async function api(path, options = {}) {
  const response = await fetch(path, {
    ...options,
    headers: {
      ...(options.headers || {}),
      'Content-Type': 'application/json',
      'X-Requested-With': 'XMLHttpRequest'
    }
  });
  const data = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(data.message || 'Xatolik yuz berdi');
  return data;
}

function escapeHtml(value) {
  return String(value ?? '').replace(/[&<>"']/g, character => ({
    '&':'&amp;',
    '<':'&lt;',
    '>':'&gt;',
    '"':'&quot;',
    "'":'&#39;'
  })[character]);
}

async function loadData() {
  if (!state.user) return;
  try {
    const [equipment, bookings, certificates] = await Promise.all([
      api('/api/equipment'),
      api('/api/bookings'),
      api('/api/certificates')
    ]);
    state.equipment = equipment;
    state.bookings = bookings;
    state.certificates = certificates;
    if (state.user?.role === 'DepartmentHead') {
      [state.users, state.audit] = await Promise.all([
        api('/api/users'),
        api('/api/audit')
      ]);
    }
    render();
  } catch (error) {
    showToast(error.message);
  }
}

function equipmentIcon() {
  return '<svg viewBox="0 0 24 24"><path d="M14.5 4.5 19 9l-9.5 9.5a2.12 2.12 0 0 1-3 0l-1-1a2.12 2.12 0 0 1 0-3zM12 7l5 5M5 21h14"/></svg>';
}

function render() {
  const certificate = state.certificates.find(x => x.studentId === state.user.id);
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
    <div class="equipment-row"><div class="equipment-visual">${equipmentIcon()}</div><div><strong>${escapeHtml(item.name)}</strong><small>${escapeHtml(item.inventoryNumber)} · ${escapeHtml(item.laboratory)}</small></div><span class="availability">Mavjud</span></div>
  `).join('');

  document.getElementById('equipmentFull').innerHTML = state.equipment.map(item => `
    <article class="equipment-card"><span class="availability">Mavjud</span><div class="equipment-visual">${equipmentIcon()}</div><h3>${escapeHtml(item.name)}</h3><p><b>Inventar:</b> ${escapeHtml(item.inventoryNumber)}</p><p>${escapeHtml(item.laboratory)}</p></article>
  `).join('');

  renderBookings();
  renderCertificate(certificate);
  renderBookingOptions();
  renderUserManagement();
}

function renderUserManagement() {
  const isHead = state.user?.role === 'DepartmentHead';
  document.getElementById('userManagementNav').style.display = isHead ? '' : 'none';
  if (!isHead) return;

  const roleLabels = { Student:'Talaba', LabAssistant:'Laborant', DepartmentHead:'Kafedra mudiri' };
  document.getElementById('userRoleTable').innerHTML = state.users.map(user => `
    <tr>
      <td><strong>${escapeHtml(user.fullName)}</strong><br><small>${escapeHtml(user.id)}</small></td>
      <td>${escapeHtml(roleLabels[user.role] || user.role)}</td>
      <td><span class="status-pill ${user.isBlocked ? 'danger' : 'success'}">${user.isBlocked ? 'Bloklangan' : 'Faol'}</span></td>
      <td><select class="role-select-inline" data-role-select="${escapeHtml(user.id)}" ${user.id === state.user.id ? 'disabled' : ''}>
        <option value="Student" ${user.role === 'Student' ? 'selected' : ''}>Talaba</option>
        <option value="LabAssistant" ${user.role === 'LabAssistant' ? 'selected' : ''}>Laborant</option>
        <option value="DepartmentHead" ${user.role === 'DepartmentHead' ? 'selected' : ''}>Kafedra mudiri</option>
      </select></td>
      <td><button class="action-button" data-role-save="${escapeHtml(user.id)}" ${user.id === state.user.id ? 'disabled' : ''}>Saqlash</button></td>
      <td><button class="action-button ${user.isBlocked ? 'accept' : 'reject'}" data-user-block="${escapeHtml(user.id)}" data-blocked="${user.isBlocked}" ${user.id === state.user.id ? 'disabled' : ''}>${user.isBlocked ? 'Blokdan chiqarish' : 'Bloklash'}</button></td>
      <td><button class="action-button" data-user-sessions="${escapeHtml(user.id)}">Sessiyalar</button></td>
    </tr>`).join('');
  document.getElementById('auditTable').innerHTML = state.audit.map(entry => `
    <tr><td>${escapeHtml(formatShort(entry.occurredAt))}</td><td>${escapeHtml(entry.userId || '—')}</td><td>${escapeHtml(entry.ipAddress || '—')}</td><td>${escapeHtml(entry.action)}</td><td>${escapeHtml(entry.outcome)}</td></tr>
  `).join('') || '<tr><td colspan="5">Audit hodisalari yo‘q</td></tr>';
}

async function showUserSessions(userId) {
  const user = state.users.find(item => item.id === userId);
  if (!user) return;

  state.sessionTarget = userId;
  document.getElementById('sessionModalTitle').textContent = `Faol sessiyalar: ${user.fullName}`;
  await loadUserSessions();
  document.getElementById('sessionModalBackdrop').classList.add('open');
}

async function loadUserSessions() {
  if (!state.sessionTarget) return;
  try {
    const sessions = await api(`/api/users/${encodeURIComponent(state.sessionTarget)}/sessions`);
    const target = document.getElementById('sessionTable');
    target.innerHTML = sessions.map(session => `
      <tr>
        <td>${escapeHtml(formatShort(session.createdAt))}</td>
        <td>${escapeHtml(formatShort(session.lastActivityAt))}${session.isCurrent ? ' · Joriy' : ''}</td>
        <td>${escapeHtml(formatShort(session.expiresAt))}</td>
        <td><button class="action-button reject" data-session-revoke="${escapeHtml(session.sessionId)}">Bekor qilish</button></td>
      </tr>`).join('') || '<tr><td colspan="4">Faol sessiyalar yo‘q</td></tr>';
  } catch (error) {
    showToast(error.message);
  }
}

function renderBookings() {
  const sorted = [...state.bookings].sort((a, b) => new Date(b.createdAt) - new Date(a.createdAt));
  document.getElementById('bookingPreview').innerHTML = (sorted.slice(0, 4).map(item => {
    const equipment = state.equipment.find(x => x.id === item.equipmentId);
    return `<div class="booking-row"><div class="booking-main"><strong>${escapeHtml(equipment?.name || 'Jihoz')}</strong><small>${escapeHtml(formatShort(item.startAt))}</small></div><span class="booking-status ${escapeHtml(item.status)}">${escapeHtml(statusNames[item.status] || item.status)}</span></div>`;
  }).join('') || '<div class="booking-row"><small>Bandlovlar hali yo‘q</small></div>');

  document.getElementById('bookingTable').innerHTML = (sorted.map(item => {
    const equipment = state.equipment.find(x => x.id === item.equipmentId);
    let actions = '';
    if (state.user?.role === 'DepartmentHead' && item.status === 'Pending') {
      actions = `<button class="action-button accept" data-action="approve" data-id="${escapeHtml(item.id)}">Tasdiqlash</button><button class="action-button reject" data-action="reject" data-id="${escapeHtml(item.id)}">Rad etish</button>`;
    } else if (state.user?.role === 'LabAssistant' && item.status === 'Approved') {
      actions = `<button class="action-button accept" data-action="check-out" data-id="${escapeHtml(item.id)}">Jihozni berish</button>`;
    } else if (state.user?.role === 'LabAssistant' && item.status === 'CheckedOut') {
      actions = `<button class="action-button accept" data-action="complete" data-id="${escapeHtml(item.id)}">Qaytarishni tasdiqlash</button>`;
    } else if (item.status !== 'Completed' && item.status !== 'Cancelled' && item.status !== 'Rejected') {
      actions = `<button class="action-button reject" data-action="cancel" data-id="${escapeHtml(item.id)}">Bekor qilish</button>`;
    }
    return `<tr><td><strong>${escapeHtml(equipment?.name || 'Jihoz')}</strong></td><td>${escapeHtml(item.studentId === 'student-1' ? 'J. Sardor' : item.studentId)}</td><td>${escapeHtml(formatShort(item.startAt))}</td><td>${escapeHtml(formatShort(item.endAt))}</td><td><span class="booking-status ${escapeHtml(item.status)}">${escapeHtml(statusNames[item.status] || item.status)}</span></td><td>${actions}</td></tr>`;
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
  document.getElementById('bookingEquipment').innerHTML = state.equipment.map(x => `<option value="${escapeHtml(x.id)}">${escapeHtml(x.name)} — ${escapeHtml(x.laboratory)}</option>`).join('');
  const tomorrow = new Date(); tomorrow.setDate(tomorrow.getDate() + 1); tomorrow.setHours(9, 0, 0, 0);
  const end = new Date(tomorrow); end.setHours(11, 0, 0, 0);
  document.getElementById('bookingStart').innerHTML = localTimeOptions(tomorrow);
  document.getElementById('bookingEnd').innerHTML = localTimeOptions(end);
}

function localTimeOptions(date) {
  const value = new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0,16);
  return `<option value="${escapeHtml(value)}">${escapeHtml(formatShort(value))}</option>`;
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
  clearTimeout(showToast.timer);
  showToast.timer = setTimeout(() => toast.classList.remove('show'), 5000);
}

function switchView(view) {
  document.querySelectorAll('.view').forEach(x => x.classList.remove('active'));
  document.getElementById(`${view}View`).classList.add('active');
  document.querySelectorAll('.nav-item').forEach(x => x.classList.toggle('active', x.dataset.view === view));
  document.getElementById('pageTitle').textContent = { dashboard:'Boshqaruv', equipment:'Jihozlar', bookings:'Bandlovlar', certificate:'Sertifikat', userManagement:'Foydalanuvchilar' }[view];
}

document.querySelectorAll('.nav-item').forEach(button => button.addEventListener('click', () => switchView(button.dataset.view)));
document.querySelectorAll('[data-view-link]').forEach(button => button.addEventListener('click', () => switchView(button.dataset.viewLink)));

function updateTwoFactorButtons() {
  const enabled = Boolean(state.user?.twoFactorEnabled);
  document.getElementById('setup2faBtn').textContent = enabled ? 'TOTP 2FA QR ko‘rsatish' : 'TOTP 2FA sozlash';
  document.getElementById('disable2faBtn').hidden = !enabled;
}

function applySession() {
  if (!state.user) {
    fetch('/api/auth/me', { credentials: 'same-origin' })
      .then(async response => {
        if (!response.ok) throw new Error();
        const data = await response.json();
        state.user = data.user;
        applySession();
      })
      .catch(() => {
        document.getElementById('authScreen').classList.add('open');
      });
    return;
  }

  document.getElementById('authScreen').classList.remove('open');
  updateTwoFactorButtons();
  document.getElementById('profileRole').textContent = roleNames[state.user.role] || state.user.role;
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

});

document.getElementById('googleLoginBtn').addEventListener('click', () => {
  window.location.assign('/api/auth/google');
});

document.getElementById('loginForm').addEventListener('submit', async event => {
  event.preventDefault();
  try {
    const username = document.getElementById('loginUsername').value;
    const password = document.getElementById('loginPassword').value;
    let totpCode = null;

    const firstResponse = await fetch('/api/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'XMLHttpRequest' },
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
      ? await api('/api/auth/login', {
          method: 'POST',
          body: JSON.stringify({ username, password, totpCode })
        })
      : firstData;
    state.user = data.user;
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
        email: document.getElementById('registerEmail').value,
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
  const email = prompt('Hisobingizga bog‘langan email manzili:');
  if (!email) return;
  try {
    const data = await api('/api/auth/password/reset-request', {
      method: 'POST',
      body: JSON.stringify({ email })
    });
    showToast(data.message);
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('setup2faBtn').addEventListener('click', async () => {
  const enabled = Boolean(state.user?.twoFactorEnabled);
  const modal = document.getElementById('totpModal');
  const startForm = document.getElementById('totpStartForm');
  const provision = document.getElementById('totpProvision');
  document.getElementById('totpCurrentCodeField').hidden = !enabled;
  document.getElementById('totpReconfigureNote').hidden = !enabled;
  document.getElementById('totpCurrentCode').value = '';
  document.getElementById('totpVerifyCode').value = '';
  document.getElementById('totpQrCode').removeAttribute('src');
  document.getElementById('totpManualSecret').textContent = '';
  document.getElementById('totpBackupCodes').textContent = '';
  document.getElementById('totpBackupSection').hidden = true;
  document.getElementById('totpVerifyForm').hidden = false;
  startForm.hidden = false;
  provision.hidden = true;
  modal.classList.add('open');
});

document.getElementById('totpStartForm').addEventListener('submit', async event => {
  event.preventDefault();
  try {
    const enabled = Boolean(state.user?.twoFactorEnabled);
    const currentCode = document.getElementById('totpCurrentCode').value.trim();
    if (enabled && !currentCode) {
      showToast('Joriy TOTP kodini kiriting');
      return;
    }

    const setup = await api('/api/auth/2fa/setup', {
      method: 'POST',
      body: JSON.stringify({ currentCode: enabled ? currentCode : null })
    });
    document.getElementById('totpStartForm').hidden = true;
    document.getElementById('totpProvision').hidden = false;
    document.getElementById('totpQrCode').src = setup.qrCodeDataUrl;
    document.getElementById('totpManualSecret').textContent = setup.secret;
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('totpVerifyForm').addEventListener('submit', async event => {
  event.preventDefault();
  try {
    const code = document.getElementById('totpVerifyCode').value.trim();
    const verified = await api('/api/auth/2fa/verify', {
      method: 'POST',
      body: JSON.stringify({ code })
    });
    state.user.twoFactorEnabled = verified.enabled;
    updateTwoFactorButtons();
    document.getElementById('totpVerifyForm').hidden = true;
    document.getElementById('totpBackupCodes').textContent = verified.backupCodes.join('\n');
    document.getElementById('totpBackupSection').hidden = false;
    showToast('TOTP 2FA yoqildi');
  } catch (error) {
    showToast(error.message);
  }
});

function closeTotpModal() {
  document.getElementById('totpModal').classList.remove('open');
}

document.getElementById('closeTotpModal').addEventListener('click', closeTotpModal);
document.getElementById('cancelTotpSetup').addEventListener('click', closeTotpModal);
document.getElementById('cancelTotpVerify').addEventListener('click', closeTotpModal);
document.getElementById('finishTotpSetup').addEventListener('click', closeTotpModal);

document.getElementById('disable2faBtn').addEventListener('click', async () => {
  if (!confirm('TOTP 2FA o‘chirilsinmi?')) return;
  const code = prompt('Authenticator ilovasidagi joriy 6 raqamli TOTP kodini kiriting:');
  if (!code) return;
  try {
    const result = await api('/api/auth/2fa/disable', {
      method: 'POST',
      body: JSON.stringify({ code })
    });
    state.user.twoFactorEnabled = result.enabled;
    updateTwoFactorButtons();
    showToast(result.message);
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('logoutAllBtn').addEventListener('click', async () => {
  try {
    await api('/api/auth/logout-all', { method:'POST', body:'{}' });
  } catch (error) {
    showToast(error.message);
  }
  state.user = null;
  applySession();
});

document.getElementById('userRoleTable').addEventListener('click', async event => {
  const button = event.target.closest('[data-role-save], [data-user-block], [data-user-sessions]');
  if (!button) return;
  const userId = button.dataset.roleSave || button.dataset.userBlock || button.dataset.userSessions;
  try {
    if (button.hasAttribute('data-role-save')) {
      const role = document.querySelector(`[data-role-select="${CSS.escape(userId)}"]`).value;
      await api(`/api/users/${encodeURIComponent(userId)}/role`, {
        method:'PUT',
        body:JSON.stringify({ role })
      });
      showToast('Rol yangilandi');
      await loadData();
    } else if (button.hasAttribute('data-user-block')) {
      const isBlocked = button.dataset.blocked === 'true';
      if (!isBlocked && !confirm('Foydalanuvchini bloklab, barcha sessiyalarini bekor qilasizmi?')) return;
      await api(`/api/users/${encodeURIComponent(userId)}/${isBlocked ? 'unblock' : 'block'}`, {
        method:'POST',
        body:'{}'
      });
      showToast(isBlocked ? 'Foydalanuvchi blokdan chiqarildi' : 'Foydalanuvchi bloklandi');
      await loadData();
    } else {
      await showUserSessions(userId);
    }
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('sessionTable').addEventListener('click', async event => {
  const button = event.target.closest('[data-session-revoke]');
  if (!button || !state.sessionTarget) return;
  try {
    await api(`/api/users/${encodeURIComponent(state.sessionTarget)}/sessions/${encodeURIComponent(button.dataset.sessionRevoke)}`, {
      method:'DELETE'
    });
    showToast('Sessiya bekor qilindi');
    await loadUserSessions();
  } catch (error) {
    showToast(error.message);
  }
});

function closeSessionModal() {
  document.getElementById('sessionModalBackdrop').classList.remove('open');
  state.sessionTarget = null;
}

document.getElementById('closeSessionModal').addEventListener('click', closeSessionModal);
document.getElementById('sessionModalBackdrop').addEventListener('click', event => {
  if (event.target.id === 'sessionModalBackdrop') closeSessionModal();
});

document.getElementById('logoutBtn').addEventListener('click', () => {
  fetch('/api/auth/logout', {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'X-Requested-With': 'XMLHttpRequest' }
  }).catch(() => {});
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
const hashParams = new URLSearchParams(window.location.hash.slice(1));
const verificationToken = hashParams.get('verify_email');
const resetToken = hashParams.get('reset_token');
window.history.replaceState({}, document.title, '/');
if (verificationToken) {
  api('/api/auth/email/verify', { method:'POST', body:JSON.stringify({ token:verificationToken }) })
    .then(result => showToast(result.message))
    .catch(error => showToast(error.message));
}
if (resetToken) {
  const newPassword = prompt('Yangi parol (kamida 10 belgi):');
  if (newPassword) {
    api('/api/auth/password/reset-confirm', {
      method:'POST',
      body:JSON.stringify({ token:resetToken, newPassword })
    }).then(result => showToast(result.message)).catch(error => showToast(error.message));
  }
}
applySession();
