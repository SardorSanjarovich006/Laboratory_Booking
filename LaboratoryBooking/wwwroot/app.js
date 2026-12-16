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

function isStaff() {
  return state.user?.role === 'LabAssistant' || state.user?.role === 'DepartmentHead';
}

function availabilityBadge(item) {
  return item.isAvailable === false
    ? '<span class="availability off">Ta’mirda</span>'
    : '<span class="availability">Mavjud</span>';
}

function emptyState(text) {
  return `<div class="empty-state">${escapeHtml(text)}</div>`;
}

function render() {
  const certificate = state.certificates.find(x => x.studentId === state.user.id);
  const valid = certificate?.isCurrentlyValid;
  const isStudent = state.user.role === 'Student';

  document.getElementById('equipmentCount').textContent = state.equipment.length;
  document.getElementById('pendingCount').textContent = state.bookings.filter(x => x.status === 'Pending').length;
  document.getElementById('approvedCount').textContent = state.bookings.filter(x => x.status === 'Approved').length;
  document.getElementById('completedCount').textContent = state.bookings.filter(x => x.status === 'Completed').length;

  const notice = document.getElementById('certificateNotice');
  const noticeStatus = document.getElementById('certificateStatus');
  notice.hidden = !isStudent;
  notice.classList.toggle('danger', !valid);
  noticeStatus.textContent = valid ? 'Faol' : 'Nofaol';
  noticeStatus.className = `status-pill ${valid ? 'success' : 'danger'}`;
  document.getElementById('certificateNoticeTitle').textContent = valid
    ? 'Xavfsizlik sertifikati faol — bandlov qila olasiz'
    : 'Bandlov qilish uchun xavfsizlik instruktajidan o‘ting';
  document.getElementById('certificateNoticeText').textContent = valid
    ? `Amal qilish muddati: ${formatDate(certificate.expiresAt)}`
    : 'Sertifikat yo‘q yoki muddati tugagan. Laborant yoki kafedra mudiriga murojaat qiling.';
  const newBooking = document.getElementById('newBookingBtn');
  newBooking.disabled = isStudent && !valid;
  newBooking.title = newBooking.disabled ? 'Avval xavfsizlik sertifikati kerak' : '';

  document.getElementById('equipmentPreview').innerHTML = state.equipment.slice(0, 4).map(item => `
    <div class="equipment-row"><div class="equipment-visual">${equipmentIcon()}</div><div class="equipment-text"><strong>${escapeHtml(item.name)}</strong><small>${escapeHtml(item.inventoryNumber)} · ${escapeHtml(item.laboratory)}</small></div>${availabilityBadge(item)}</div>
  `).join('') || emptyState('Jihozlar hali qo‘shilmagan');

  const canBook = isStudent && valid;
  document.getElementById('equipmentFull').innerHTML = state.equipment.map(item => `
    <article class="equipment-card"><div class="equipment-card-top"><div class="equipment-visual">${equipmentIcon()}</div>${availabilityBadge(item)}</div><h3>${escapeHtml(item.name)}</h3><p><b>Inventar:</b> ${escapeHtml(item.inventoryNumber)}</p><p>${escapeHtml(item.laboratory)}</p>${canBook && item.isAvailable !== false ? `<button class="secondary-button small" data-book-equipment="${escapeHtml(item.id)}">Band qilish</button>` : ''}</article>
  `).join('') || emptyState('Jihozlar hali qo‘shilmagan');

  renderBookings();
  renderCertificate(certificate);
  renderBookingOptions();
  renderUserManagement();
  labelTableCells();
}

// Telefonda jadval qatorlari kartochkaga aylanadi; har katakka ustun nomi yoziladi.
function labelTableCells(root = document) {
  root.querySelectorAll('.table-wrap table').forEach(table => {
    table.classList.add('cards');
    const headers = [...table.querySelectorAll('thead th')].map(th => th.textContent.trim());
    table.querySelectorAll('tbody tr').forEach(row => {
      [...row.children].forEach((cell, index) => cell.setAttribute('data-label', headers[index] || ''));
    });
  });
}

function renderUserManagement() {
  const isHead = state.user?.role === 'DepartmentHead';
  document.getElementById('userManagementNav').hidden = !isHead;
  if (!isHead) return;

  const roleLabels = { Student:'Talaba', LabAssistant:'Laborant', DepartmentHead:'Kafedra mudiri' };
  document.getElementById('userRoleTable').innerHTML = state.users.map(user => `
    <tr>
      <td><strong>${escapeHtml(user.fullName)}</strong><br><small class="muted">${escapeHtml(user.id)}</small></td>
      <td>${escapeHtml(roleLabels[user.role] || user.role)}</td>
      <td><span class="status-pill ${user.isBlocked ? 'danger' : 'success'}">${user.isBlocked ? 'Bloklangan' : 'Faol'}</span></td>
      <td><select class="role-select-inline" data-role-select="${escapeHtml(user.id)}" ${user.id === state.user.id ? 'disabled' : ''}>
        <option value="Student" ${user.role === 'Student' ? 'selected' : ''}>Talaba</option>
        <option value="LabAssistant" ${user.role === 'LabAssistant' ? 'selected' : ''}>Laborant</option>
        <option value="DepartmentHead" ${user.role === 'DepartmentHead' ? 'selected' : ''}>Kafedra mudiri</option>
      </select></td>
      <td class="actions-cell"><button class="action-button" data-role-save="${escapeHtml(user.id)}" ${user.id === state.user.id ? 'disabled' : ''}>Saqlash</button></td>
      <td class="actions-cell"><button class="action-button ${user.isBlocked ? 'accept' : 'reject'}" data-user-block="${escapeHtml(user.id)}" data-blocked="${user.isBlocked}" ${user.id === state.user.id ? 'disabled' : ''}>${user.isBlocked ? 'Blokdan chiqarish' : 'Bloklash'}</button></td>
      <td class="actions-cell"><button class="action-button" data-user-sessions="${escapeHtml(user.id)}">Sessiyalar</button></td>
    </tr>`).join('');
  document.getElementById('auditTable').innerHTML = state.audit.map(entry => `
    <tr><td class="nowrap">${escapeHtml(formatShort(entry.occurredAt))}</td><td>${escapeHtml(userLabel(entry.userId))}</td><td>${escapeHtml(entry.ipAddress || '—')}</td><td><code>${escapeHtml(entry.action)}</code></td><td><span class="outcome ${escapeHtml(entry.outcome)}">${escapeHtml(entry.outcome)}</span></td><td class="detail-cell" title="${escapeHtml(entry.detail || '')}">${escapeHtml(entry.detail || '—')}</td></tr>
  `).join('') || '<tr><td colspan="6" class="empty-cell">Audit hodisalari yo‘q</td></tr>';
}

function userLabel(userId) {
  if (!userId) return '—';
  return state.users.find(x => x.id === userId)?.fullName || userId;
}

async function showUserSessions(userId) {
  const user = state.users.find(item => item.id === userId);
  if (!user) return;

  state.sessionTarget = userId;
  document.getElementById('sessionModalTitle').textContent = `Faol sessiyalar: ${user.fullName}`;
  await loadUserSessions();
  openModal('sessionModalBackdrop');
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
        <td class="actions-cell"><button class="action-button reject" data-session-revoke="${escapeHtml(session.sessionId)}">Bekor qilish</button></td>
      </tr>`).join('') || '<tr><td colspan="4" class="empty-cell">Faol sessiyalar yo‘q</td></tr>';
    labelTableCells(document.getElementById('sessionModalBackdrop'));
  } catch (error) {
    showToast(error.message);
  }
}

function renderBookings() {
  const sorted = [...state.bookings].sort((a, b) => new Date(b.createdAt) - new Date(a.createdAt));
  document.getElementById('bookingPreview').innerHTML = (sorted.slice(0, 4).map(item => {
    const equipment = state.equipment.find(x => x.id === item.equipmentId);
    return `<div class="booking-row"><div class="booking-main"><strong>${escapeHtml(equipment?.name || 'Jihoz')}</strong><small>${escapeHtml(formatRange(item.startAt, item.endAt))}${isStaff() ? ' · ' + escapeHtml(item.studentName || item.studentId) : ''}</small></div><span class="booking-status ${escapeHtml(item.status)}">${escapeHtml(statusNames[item.status] || item.status)}</span></div>`;
  }).join('') || emptyState(state.user?.role === 'Student' ? 'Bandlovlar hali yo‘q. “Yangi bandlov” tugmasi orqali jihoz band qiling.' : 'Hozircha so‘rovlar yo‘q'));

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
    const reason = item.status === 'Rejected' && item.rejectionReason ? `<small class="muted reason">${escapeHtml(item.rejectionReason)}</small>` : '';
    return `<tr><td><strong>${escapeHtml(equipment?.name || 'Jihoz')}</strong></td><td>${escapeHtml(item.studentName || item.studentId)}</td><td class="nowrap">${escapeHtml(formatShort(item.startAt))}</td><td class="nowrap">${escapeHtml(formatShort(item.endAt))}</td><td><span class="booking-status ${escapeHtml(item.status)}">${escapeHtml(statusNames[item.status] || item.status)}</span>${reason}</td><td class="actions-cell">${actions || '<span class="muted">—</span>'}</td></tr>`;
  }).join('') || '<tr><td colspan="6" class="empty-cell">Bandlovlar topilmadi</td></tr>');
}

function renderCertificate(certificate) {
  const staff = isStaff();
  document.getElementById('studentCertificate').hidden = staff;
  document.getElementById('staffCertificates').hidden = !staff;

  if (!staff) {
    const valid = certificate?.isCurrentlyValid;
    document.getElementById('certStudentName').textContent = state.user.fullName;
    const stateEl = document.getElementById('certState');
    stateEl.textContent = valid ? 'Faol' : 'Nofaol';
    stateEl.className = valid ? 'ok-text' : 'bad-text';
    document.getElementById('certInstruction').textContent = certificate?.safetyInstructionCompleted ? 'O‘tgan' : 'O‘tmagan';
    document.getElementById('certExpiry').textContent = certificate?.expiresAt ? formatDate(certificate.expiresAt) : '—';
    return;
  }

  document.getElementById('certificateTable').innerHTML = state.certificates.map(cert => {
    const valid = cert.isCurrentlyValid;
    const expired = cert.expiresAt && new Date(cert.expiresAt) <= new Date();
    const label = valid ? 'Faol' : cert.expiresAt ? (expired ? 'Muddati tugagan' : 'Nofaol') : 'Berilmagan';
    return `<tr>
      <td><strong>${escapeHtml(cert.studentName || cert.studentId)}</strong><br><small class="muted">${escapeHtml(cert.studentId)}</small></td>
      <td>${cert.safetyInstructionCompleted ? 'O‘tgan' : 'O‘tmagan'}</td>
      <td><span class="status-pill inline ${valid ? 'success' : 'danger'}">${label}</span></td>
      <td class="nowrap">${cert.expiresAt ? escapeHtml(formatDate(cert.expiresAt)) : '—'}</td>
      <td class="actions-cell">
        <button class="action-button accept" data-cert-action="renew" data-student="${escapeHtml(cert.studentId)}">${cert.expiresAt ? '6 oyga yangilash' : 'Sertifikat berish'}</button>
        ${valid ? `<button class="action-button reject" data-cert-action="expire" data-student="${escapeHtml(cert.studentId)}">Muddatini tugatish</button>` : ''}
      </td>
    </tr>`;
  }).join('') || '<tr><td colspan="5" class="empty-cell">Talabalar topilmadi</td></tr>';
}

function renderBookingOptions() {
  const select = document.getElementById('bookingEquipment');
  const previous = select.value;
  select.innerHTML = state.equipment.filter(x => x.isAvailable !== false)
    .map(x => `<option value="${escapeHtml(x.id)}">${escapeHtml(x.name)} — ${escapeHtml(x.laboratory)}</option>`).join('');
  if (previous) select.value = previous;
}

function toLocalInput(date) {
  return new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
}

function openBookingModal(equipmentId) {
  const start = new Date(); start.setDate(start.getDate() + 1); start.setHours(9, 0, 0, 0);
  const end = new Date(start); end.setHours(11, 0, 0, 0);
  const startInput = document.getElementById('bookingStart');
  const endInput = document.getElementById('bookingEnd');
  startInput.min = endInput.min = toLocalInput(new Date());
  startInput.value = toLocalInput(start);
  endInput.value = toLocalInput(end);
  if (equipmentId) document.getElementById('bookingEquipment').value = equipmentId;
  openModal('bookingModal');
}

// Brauzerlar uz-UZ oy nomlarini bir xil chiqarmaydi ("M12"), shuning uchun nomlar qo'lda beriladi.
const monthNames = ['yanvar','fevral','mart','aprel','may','iyun','iyul','avgust','sentabr','oktabr','noyabr','dekabr'];
const weekdayNames = ['yakshanba','dushanba','seshanba','chorshanba','payshanba','juma','shanba'];
const pad2 = n => String(n).padStart(2, '0');
const time = d => `${pad2(d.getHours())}:${pad2(d.getMinutes())}`;

function formatDate(value) {
  const d = new Date(value);
  return `${d.getDate()}-${monthNames[d.getMonth()]}, ${d.getFullYear()}`;
}
function formatShort(value) {
  const d = new Date(value);
  const year = d.getFullYear() !== new Date().getFullYear() ? ` ${d.getFullYear()}` : '';
  return `${d.getDate()}-${monthNames[d.getMonth()].slice(0, 3)}${year}, ${time(d)}`;
}
function formatRange(start, end) {
  const s = new Date(start), e = new Date(end);
  return s.toDateString() === e.toDateString() ? `${formatShort(start)}–${time(e)}` : `${formatShort(start)} → ${formatShort(end)}`;
}

function openModal(id) {
  document.getElementById(id).classList.add('open');
  const focusable = document.querySelector(`#${id} input:not([type=hidden]), #${id} select`);
  setTimeout(() => { if (focusable && focusable.offsetParent) focusable.focus(); }, 30);
}
function closeModal(id) {
  document.getElementById(id).classList.remove('open');
  if (id === 'sessionModalBackdrop') state.sessionTarget = null;
  if (id === 'askModal' && askModal.resolve) { askModal.resolve(null); askModal.resolve = null; }
}

// Brauzerning prompt() oynasi o'rniga ilova uslubidagi kiritish oynasi. Bekor qilinsa null qaytaradi.
function askModal({ title, subtitle = '', label, value = '', submitText = 'Tasdiqlash', danger = false, numeric = false, maxLength = 200 }) {
  if (askModal.resolve) askModal.resolve(null);
  document.getElementById('askTitle').textContent = title;
  document.getElementById('askSubtitle').textContent = subtitle;
  document.getElementById('askLabel').firstChild.textContent = label + ' ';
  const input = document.getElementById('askInput');
  input.value = value;
  input.maxLength = maxLength;
  input.inputMode = numeric ? 'numeric' : 'text';
  input.autocomplete = numeric ? 'one-time-code' : 'off';
  const submit = document.getElementById('askSubmit');
  submit.textContent = submitText;
  submit.classList.toggle('danger', danger);
  return new Promise(resolve => {
    askModal.resolve = resolve;
    openModal('askModal');
    setTimeout(() => input.select(), 40);
  });
}

document.getElementById('askForm').addEventListener('submit', event => {
  event.preventDefault();
  const value = document.getElementById('askInput').value.trim();
  if (!value) { document.getElementById('askInput').focus(); return; }
  const resolve = askModal.resolve;
  askModal.resolve = null;
  document.getElementById('askModal').classList.remove('open');
  resolve?.(value);
});

async function withBusy(button, work) {
  if (!button) return work();
  if (button.disabled) return;
  button.disabled = true;
  button.classList.add('busy');
  try { return await work(); }
  finally { button.disabled = false; button.classList.remove('busy'); }
}

function showToast(message, type = 'error') {
  const toast = document.getElementById('toast');
  toast.textContent = message;
  toast.className = `toast show ${type}`;
  clearTimeout(showToast.timer);
  showToast.timer = setTimeout(() => toast.classList.remove('show'), 5000);
}

function switchView(view) {
  document.querySelectorAll('.view').forEach(x => x.classList.remove('active'));
  document.getElementById(`${view}View`).classList.add('active');
  document.querySelectorAll('.nav-item').forEach(x => x.classList.toggle('active', x.dataset.view === view));
  document.getElementById('pageTitle').textContent = { dashboard:'Boshqaruv', equipment:'Jihozlar', bookings:'Bandlovlar', certificate:'Sertifikat', userManagement:'Foydalanuvchilar' }[view];
  setAccountMenu(false);
  window.scrollTo({ top: 0 });
}

function setAccountMenu(open) {
  document.querySelector('.sidebar').classList.toggle('menu-open', open);
  document.getElementById('profileToggle').setAttribute('aria-expanded', String(open));
}
document.getElementById('profileToggle').addEventListener('click', () => {
  setAccountMenu(!document.querySelector('.sidebar').classList.contains('menu-open'));
});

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
        resetLoginForm();
        setAccountMenu(false);
        document.body.classList.remove('signed-in');
        document.getElementById('authScreen').classList.add('open');
      });
    return;
  }

  document.getElementById('authScreen').classList.remove('open');
  document.body.classList.add('signed-in');
  if (state.user.role !== 'DepartmentHead' && document.getElementById('userManagementView').classList.contains('active')) switchView('dashboard');
  updateTwoFactorButtons();
  document.getElementById('profileRole').textContent = roleNames[state.user.role] || state.user.role;
  document.getElementById('profileName').textContent = state.user.fullName;
  const initials = state.user.fullName.split(/\s+/).filter(Boolean).slice(0, 2).map(x => x[0]).join('').toUpperCase();
  document.getElementById('avatarText').textContent = initials || 'U';
  document.getElementById('newBookingBtn').hidden = state.user.role !== 'Student';
  document.getElementById('userManagementNav').hidden = state.user.role !== 'DepartmentHead';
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

function resetLoginForm() {
  document.getElementById('loginPassword').value = '';
  document.getElementById('loginTotp').value = '';
  document.getElementById('loginTotpField').hidden = true;
}

document.getElementById('loginForm').addEventListener('submit', async event => {
  event.preventDefault();
  await withBusy(event.submitter, async () => {
    try {
      const username = document.getElementById('loginUsername').value.trim();
      const password = document.getElementById('loginPassword').value;
      const totpField = document.getElementById('loginTotpField');
      const totpCode = totpField.hidden ? null : document.getElementById('loginTotp').value.trim();
      if (!totpField.hidden && !totpCode) {
        showToast('Authenticator ilovasidagi kodni kiriting');
        document.getElementById('loginTotp').focus();
        return;
      }

      const response = await fetch('/api/auth/login', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'XMLHttpRequest' },
        body: JSON.stringify(totpCode ? { username, password, totpCode } : { username, password })
      });
      const data = await response.json().catch(() => ({}));

      if (response.status === 401 && data.mfaRequired && !totpCode) {
        totpField.hidden = false;
        document.getElementById('loginTotp').focus();
        showToast('Hisobda 2FA yoqilgan: authenticator kodini kiriting', 'info');
        return;
      }
      if (!response.ok) throw new Error(data.message || 'Kirish amalga oshmadi');

      state.user = data.user;
      resetLoginForm();
      applySession();
    } catch (error) {
      showToast(error.message);
    }
  });
});
['loginUsername', 'loginPassword'].forEach(id => document.getElementById(id).addEventListener('input', () => {
  document.getElementById('loginTotpField').hidden = true;
  document.getElementById('loginTotp').value = '';
}));

document.getElementById('registerForm').addEventListener('submit', async event => {
  event.preventDefault();
  await withBusy(event.submitter, async () => { try {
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
    document.getElementById('loginUsername').value = document.getElementById('registerUsername').value.trim();
    event.target.reset();
    document.querySelector('[data-auth-tab="login"]').click();
    showToast('Ro‘yxatdan o‘tdingiz. Emailingizga kelgan havola orqali manzilni tasdiqlang, so‘ng kiring.', 'success');
  } catch (error) {
    showToast(error.message);
  } });
});

function openResetModal(token) {
  state.resetToken = token || null;
  document.getElementById('resetRequestForm').hidden = Boolean(token);
  document.getElementById('resetConfirmForm').hidden = !token;
  document.getElementById('resetModalTitle').textContent = token ? 'Yangi parol o‘rnatish' : 'Parolni tiklash';
  document.getElementById('resetModalSubtitle').textContent = token
    ? 'Kamida 10 belgi; keng tarqalgan parollar qabul qilinmaydi'
    : 'Hisobingizga bog‘langan emailni kiriting';
  document.getElementById('resetRequestForm').reset();
  document.getElementById('resetConfirmForm').reset();
  const login = document.getElementById('loginUsername').value.trim();
  if (!token && login.includes('@')) document.getElementById('resetEmail').value = login;
  openModal('resetModal');
}

document.getElementById('passwordResetBtn').addEventListener('click', () => openResetModal());

document.getElementById('resetRequestForm').addEventListener('submit', async event => {
  event.preventDefault();
  await withBusy(event.submitter, async () => {
    try {
      const data = await api('/api/auth/password/reset-request', {
        method: 'POST',
        body: JSON.stringify({ email: document.getElementById('resetEmail').value.trim() })
      });
      closeModal('resetModal');
      showToast(data.message, 'success');
    } catch (error) {
      showToast(error.message);
    }
  });
});

document.getElementById('resetConfirmForm').addEventListener('submit', async event => {
  event.preventDefault();
  const newPassword = document.getElementById('resetNewPassword').value;
  if (newPassword !== document.getElementById('resetNewPassword2').value) {
    showToast('Parollar bir xil emas');
    return;
  }
  await withBusy(event.submitter, async () => {
    try {
      const result = await api('/api/auth/password/reset-confirm', {
        method: 'POST',
        body: JSON.stringify({ token: state.resetToken, newPassword })
      });
      state.resetToken = null;
      closeModal('resetModal');
      showToast(result.message, 'success');
    } catch (error) {
      showToast(error.message);
    }
  });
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
  openModal('totpModal');
  setAccountMenu(false);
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
    showToast('TOTP 2FA yoqildi', 'success');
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
  setAccountMenu(false);
  const code = await askModal({
    title: 'TOTP 2FA’ni o‘chirish',
    subtitle: 'O‘chirilgach maxfiy kalit va zaxira kodlar bekor qilinadi',
    label: 'Authenticator ilovasidagi joriy 6 raqamli kod',
    submitText: '2FA’ni o‘chirish',
    danger: true,
    numeric: true,
    maxLength: 20
  });
  if (!code) return;
  try {
    const result = await api('/api/auth/2fa/disable', {
      method: 'POST',
      body: JSON.stringify({ code })
    });
    state.user.twoFactorEnabled = result.enabled;
    updateTwoFactorButtons();
    showToast(result.message, 'success');
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('logoutAllBtn').addEventListener('click', async event => {
  if (!confirm('Barcha qurilmalardagi sessiyalar yopilsinmi?')) return;
  await signOut(event.currentTarget, () => api('/api/auth/logout-all', { method:'POST', body:'{}' }));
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
      showToast('Rol yangilandi', 'success');
      await loadData();
    } else if (button.hasAttribute('data-user-block')) {
      const isBlocked = button.dataset.blocked === 'true';
      if (!isBlocked && !confirm('Foydalanuvchini bloklab, barcha sessiyalarini bekor qilasizmi?')) return;
      await api(`/api/users/${encodeURIComponent(userId)}/${isBlocked ? 'unblock' : 'block'}`, {
        method:'POST',
        body:'{}'
      });
      showToast(isBlocked ? 'Foydalanuvchi blokdan chiqarildi' : 'Foydalanuvchi bloklandi', 'success');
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
    showToast('Sessiya bekor qilindi', 'success');
    await loadUserSessions();
  } catch (error) {
    showToast(error.message);
  }
});

document.getElementById('closeSessionModal').addEventListener('click', () => closeModal('sessionModalBackdrop'));

// Barcha modallar fon ustiga bosish va Escape bilan yopiladi.
document.querySelectorAll('.modal-backdrop').forEach(backdrop => {
  backdrop.addEventListener('mousedown', event => {
    if (event.target === backdrop) closeModal(backdrop.id);
  });
});
document.querySelectorAll('[data-close-modal]').forEach(button => {
  button.addEventListener('click', () => closeModal(button.dataset.closeModal));
});
document.addEventListener('keydown', event => {
  if (event.key !== 'Escape') return;
  const open = [...document.querySelectorAll('.modal-backdrop.open')].pop();
  if (open) closeModal(open.id);
  else setAccountMenu(false);
});

// Avval server sessiyani bekor qilishini kutamiz; aks holda /api/auth/me eski cookie bilan
// foydalanuvchini qayta "kiritib" yuborardi va keyingi so'rovlar 401 xatosini ko'rsatardi.
async function signOut(button, request) {
  setAccountMenu(false);
  await withBusy(button, async () => {
    try { await request(); } catch (error) { showToast(error.message); }
  });
  state.user = null;
  Object.assign(state, { equipment: [], bookings: [], certificates: [], users: [], audit: [] });
  document.body.classList.remove('signed-in');
  document.getElementById('authScreen').classList.add('open');
  resetLoginForm();
  switchView('dashboard');
}

document.getElementById('logoutBtn').addEventListener('click', event => signOut(event.currentTarget, () =>
  fetch('/api/auth/logout', {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'X-Requested-With': 'XMLHttpRequest' }
  })));

document.getElementById('refreshBtn').addEventListener('click', event => {
  withBusy(event.currentTarget, async () => {
    await loadData();
    showToast('Ma’lumotlar yangilandi', 'info');
  });
});

document.getElementById('newBookingBtn').addEventListener('click', () => openBookingModal());
document.getElementById('closeModal').addEventListener('click', () => closeModal('bookingModal'));
document.getElementById('cancelModal').addEventListener('click', () => closeModal('bookingModal'));
document.getElementById('equipmentFull').addEventListener('click', event => {
  const button = event.target.closest('[data-book-equipment]');
  if (button) openBookingModal(button.dataset.bookEquipment);
});
document.getElementById('bookingStart').addEventListener('change', event => {
  const start = new Date(event.target.value);
  const endInput = document.getElementById('bookingEnd');
  if (!isNaN(start) && (!endInput.value || new Date(endInput.value) <= start)) {
    endInput.value = toLocalInput(new Date(start.getTime() + 2 * 3600000));
  }
  endInput.min = event.target.value;
});

document.getElementById('bookingForm').addEventListener('submit', async event => {
  event.preventDefault();
  const start = new Date(document.getElementById('bookingStart').value);
  const end = new Date(document.getElementById('bookingEnd').value);
  if (isNaN(start) || isNaN(end)) { showToast('Boshlanish va tugash vaqtini tanlang'); return; }
  if (end <= start) { showToast('Tugash vaqti boshlanishdan keyin bo‘lishi kerak'); return; }
  if (start <= new Date()) { showToast('Boshlanish vaqti kelajakda bo‘lishi kerak'); return; }
  await withBusy(event.submitter, async () => {
    try {
      const equipmentId = document.getElementById('bookingEquipment').value;
      await api(`/api/bookings?equipmentId=${encodeURIComponent(equipmentId)}`, { method:'POST', body:JSON.stringify({ startAt: start.toISOString(), endAt: end.toISOString() }) });
      closeModal('bookingModal');
      showToast('Bandlov yaratildi — kafedra mudiri tasdiqlashini kuting', 'success');
      await loadData();
    } catch (error) { showToast(error.message); }
  });
});

document.getElementById('bookingTable').addEventListener('click', async event => {
  const button = event.target.closest('[data-action]');
  if (!button) return;
  try {
    const action = button.dataset.action;
    const id = encodeURIComponent(button.dataset.id);
    if (action === 'reject') {
      const reason = await askModal({
        title: 'Bandlovni rad etish',
        subtitle: 'Sabab talabaga ko‘rsatiladi',
        label: 'Rad etish sababi',
        value: 'Jihoz hozirda mavjud emas',
        submitText: 'Rad etish',
        danger: true
      });
      if (reason === null) return;
      await withBusy(button, () => api(`/api/bookings/${id}/reject`, { method:'PATCH', body:JSON.stringify({ reason }) }));
    } else {
      if (action === 'cancel' && !confirm('Bandlov bekor qilinsinmi?')) return;
      await withBusy(button, () => api(`/api/bookings/${id}/${action}`, { method:'PATCH' }));
    }
    const done = { approve:'Bandlov tasdiqlandi', reject:'Bandlov rad etildi', cancel:'Bandlov bekor qilindi', 'check-out':'Jihoz talabaga berildi', complete:'Jihoz qaytarildi' };
    showToast(done[action] || 'Amal bajarildi', 'success');
    await loadData();
  } catch (error) { showToast(error.message); }
});

document.getElementById('certificateTable').addEventListener('click', async event => {
  const button = event.target.closest('[data-cert-action]');
  if (!button) return;
  const student = encodeURIComponent(button.dataset.student);
  try {
    if (button.dataset.certAction === 'expire') {
      if (!confirm('Sertifikat muddati tugatilsinmi? Talabaning faol bandlovlari bekor qilinadi.')) return;
      await withBusy(button, () => api(`/api/students/${student}/certificate/expire`, { method:'POST', body:'{}' }));
      showToast('Sertifikat muddati tugatildi', 'success');
    } else {
      if (!confirm('Talaba xavfsizlik instruktajidan o‘tganini tasdiqlaysizmi? Sertifikat 6 oyga beriladi.')) return;
      const expiresAt = new Date();
      expiresAt.setMonth(expiresAt.getMonth() + 6);
      await withBusy(button, () => api(`/api/students/${student}/certificate/renew`, { method:'POST', body:JSON.stringify({ expiresAt: expiresAt.toISOString(), safetyInstructionCompleted:true }) }));
      showToast('Sertifikat 6 oyga berildi', 'success');
    }
    await loadData();
  } catch (error) { showToast(error.message); }
});

const today = new Date();
document.getElementById('todayLabel').textContent = `${weekdayNames[today.getDay()][0].toUpperCase()}${weekdayNames[today.getDay()].slice(1)}, ${formatDate(today)}`;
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
    .then(result => showToast(result.message, 'success'))
    .catch(error => showToast(error.message));
}
if (resetToken) {
  openResetModal(resetToken);
}
applySession();

// Fon bezaklari: laboratoriya mavzusidagi kichik, xira, sekin harakatlanuvchi belgilar.
// Faqat bezak: aria-hidden, pointer-events yo'q, reduced-motion'da to'xtaydi.
(function renderLabDecor() {
  const icons = {
    flask: '<path d="M9 3h6M10 3v5l-5 8.5A2.5 2.5 0 0 0 7.2 20h9.6a2.5 2.5 0 0 0 2.2-3.5L14 8V3M8 15h8"/>',
    atom: '<circle cx="12" cy="12" r="1.6"/><ellipse cx="12" cy="12" rx="10" ry="4"/><ellipse cx="12" cy="12" rx="10" ry="4" transform="rotate(60 12 12)"/><ellipse cx="12" cy="12" rx="10" ry="4" transform="rotate(120 12 12)"/>',
    microscope: '<path d="M6 18h8M3 22h18M14 22a7 7 0 1 0 0-14h-1M9 14h2M9 12a2 2 0 0 1-2-2V6h6v4a2 2 0 0 1-2 2zM12 6V3a1 1 0 0 0-1-1H9a1 1 0 0 0-1 1v3"/>',
    gear: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06A1.65 1.65 0 0 0 4.68 15a1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06A1.65 1.65 0 0 0 9 4.68a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06A1.65 1.65 0 0 0 19.4 9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/>',
    tube: '<path d="M14.5 2v17.5a2.5 2.5 0 0 1-5 0V2M8.5 2h7M9.5 14h5"/>',
    dna: '<path d="M7 3c0 6 10 6 10 12s-10 6-10 6M17 3c0 6-10 6-10 12M17 21c0-2-1-3.5-2.5-4.5M8 6h8M8.5 18h7M9.5 9.5h5"/>'
  };
  // [ikon, chapdan %, yuqoridan %, o'lcham px, animatsiya, davomiylik s, faqat katta ekranda]
  const layouts = {
    app: [
      ['atom', 94, 88, 46, 'spin', 40, false],
      ['gear', 22, 90, 34, 'spin-rev', 50, true],
      ['flask', 58, 93, 30, 'float', 9, true],
      ['microscope', 96, 52, 38, 'float', 11, true],
      ['dna', 40, 70, 32, 'float', 13, true]
    ],
    auth: [
      ['atom', 12, 18, 64, 'spin', 36, false],
      ['flask', 84, 22, 48, 'float', 8, false],
      ['microscope', 10, 78, 54, 'float', 10, true],
      ['gear', 88, 76, 50, 'spin-rev', 45, false],
      ['tube', 72, 88, 36, 'float', 12, true],
      ['dna', 30, 90, 40, 'float', 14, true]
    ]
  };
  document.querySelectorAll('[data-decor]').forEach(container => {
    container.innerHTML = (layouts[container.dataset.decor] || []).map(([icon, x, y, size, motion, seconds, wideOnly], index) =>
      `<span class="decor-item ${motion}${wideOnly ? ' wide-only' : ''}" style="left:${x}%;top:${y}%;width:${size}px;height:${size}px;animation-duration:${seconds}s;animation-delay:-${index * 1.7}s">` +
      `<svg viewBox="0 0 24 24">${icons[icon]}</svg></span>`).join('');
  });
})();
