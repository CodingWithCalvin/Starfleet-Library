// Preview and export both sample the original image, never an earlier preview.
const minEdge = 20;
const maxBytes = 5 * 1024 * 1024;

function frame(image, turns, settings) {
  const {top, right, bottom, left, straighten} = settings;
  const w = turns % 2 ? image.naturalHeight : image.naturalWidth;
  const h = turns % 2 ? image.naturalWidth : image.naturalHeight;
  const radians = straighten * Math.PI / 180;
  // Trim the corners of a tilted scan without stretching the cover or adding borders.
  const scale = 1 / (Math.cos(radians) + Math.abs(Math.sin(radians)) * Math.max(w / h, h / w));
  const fullWidth = Math.floor(w * scale);
  const fullHeight = Math.floor(h * scale);
  return {
    angle: turns * Math.PI / 2 + radians,
    width: fullWidth - left - right, height: fullHeight - top - bottom,
    x: fullWidth / 2 - left, y: fullHeight / 2 - top
  };
}

function draw(canvas, image, area, settings, maxEdge = Infinity) {
  const scale = Math.min(1, maxEdge / Math.max(area.width, area.height));
  canvas.width = Math.max(1, Math.round(area.width * scale));
  canvas.height = Math.max(1, Math.round(area.height * scale));
  const ctx = canvas.getContext('2d', {willReadFrequently:true});
  if (!ctx) throw new Error('Unable to prepare this cover. Close other tabs and try again.');
  ctx.imageSmoothingQuality = 'high';
  ctx.scale(canvas.width / area.width, canvas.height / area.height);
  ctx.translate(area.x, area.y);
  ctx.rotate(area.angle);
  ctx.drawImage(image, -image.naturalWidth / 2, -image.naturalHeight / 2);

  // Canvas filters aren't available in every mobile browser.
  const {brightness, contrast, saturation} = settings;
  if (!brightness && !contrast && !saturation) return;
  const pixels = ctx.getImageData(0, 0, canvas.width, canvas.height);
  const data = pixels.data;
  const gain = 1 + contrast / 100;
  const offset = 128 * (1 - gain) + brightness * 2.55;
  const color = saturation / 100;
  for (let i = 0; i < data.length; i += 4) {
    const gray = .2126 * data[i] + .7152 * data[i+1] + .0722 * data[i+2];
    for (let k = i; k < i + 3; k++) data[k] = (data[k] + (data[k] - gray) * color) * gain + offset;
  }
  ctx.putImageData(pixels, 0, 0);
}

async function encode(image, area, settings) {
  const canvas = document.createElement('canvas');
  try {
    draw(canvas, image, area, settings);
    // Avoid a second lossy encoding when a lossless upload fits the server's limit.
    if (area.width * area.height <= 1200000) {
      const png = await new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
      if (png && png.size <= maxBytes) return png;
    }
    for (const quality of [.97, .92, .86]) {
      const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg', quality));
      if (!blob) throw new Error('Could not save the edited cover. Try a smaller image.');
      if (blob.size <= maxBytes) return blob;
    }
    throw new Error('The edited cover exceeds 5 MB. Crop more of the image and try again.');
  } finally {
    canvas.width = canvas.height = 0;
  }
}

function slider(key, label, min, max, step = 1) {
  return `<div class="cover-adjustment">
    <label for="edit-${key}">${label}</label><output for="edit-${key}"></output>
    <input id="edit-${key}" name="${key}" type="range" min="${min}" max="${max}" step="${step}" value="0">
  </div>`;
}

const controls = `<div class="dialog-header">
    <h2 id="cover-editor-title">Edit cover</h2><button type="button" class="cancel" aria-label="Close cover editor">✕</button>
  </div>
  <div class="cover-workspace">
    <div class="cover-stage">
      <canvas aria-label="Edited cover preview" role="img"></canvas>
      <span class="cover-size"></span>
    </div>
    <fieldset disabled>
      <div class="cover-rotation">
        <button type="button" value="-1"><span aria-hidden="true">↶</span> Rotate left</button>
        <button type="button" value="1"><span aria-hidden="true">↷</span> Rotate right</button>
      </div>
      <div class="cover-modes" aria-label="Editing tools" role="group">
        <button type="button" aria-pressed="true" aria-controls="cover-adjust">Adjust</button>
        <button type="button" aria-pressed="false" aria-controls="cover-crop">Crop</button>
      </div>
      <div id="cover-adjust">
        ${slider('straighten','Straighten',-15,15,.1)}
        ${slider('brightness','Brightness',-50,50)}
        ${slider('contrast','Contrast',-75,75)}
        ${slider('saturation','Saturation',-100,100)}
      </div>
      <div id="cover-crop" hidden>
        ${slider('top','Top',0,0)}${slider('bottom','Bottom',0,0)}
        ${slider('left','Left',0,0)}${slider('right','Right',0,0)}
      </div>
    </fieldset>
  </div>
  <p role="alert" hidden></p>
  <div class="cover-editor-actions">
    <button type="button" class="reset" disabled>Reset</button>
    <button type="button" class="cancel">Cancel</button>
    <button type="button" class="primary" disabled>Apply changes</button>
  </div>`;

export async function editCover(image, apply) {
  const parent = image.closest('dialog');
  const editor = document.createElement('dialog');
  editor.className = 'cover-editor';
  editor.setAttribute('aria-labelledby','cover-editor-title');
  editor.innerHTML = controls;
  document.body.append(editor);
  const controller = new AbortController();
  const {signal} = controller;
  const fields = editor.querySelector('fieldset');
  const inputs = Array.from(fields.querySelectorAll('input'));
  const size = editor.querySelector('.cover-size');
  const preview = editor.querySelector('canvas');
  const error = editor.querySelector('[role=alert]');
  const save = editor.querySelector('.primary');
  const reset = editor.querySelector('.reset');
  let turns = 0;
  let settings;
  let area;
  let pendingFrame;
  function close() {
    controller.abort();
    cancelAnimationFrame(pendingFrame);
    editor.close();
    editor.remove();
  }
  parent.addEventListener('close', close, {signal});
  editor.oncancel = event => { event.preventDefault(); close(); };
  for (const button of editor.querySelectorAll('.cancel')) button.onclick = close;
  for (const mode of fields.querySelectorAll('[aria-controls]')) {
    mode.onclick = () => {
      for (const button of fields.querySelectorAll('[aria-controls]')) {
        button.setAttribute('aria-pressed', String(button === mode));
        editor.querySelector('#' + button.getAttribute('aria-controls')).hidden = button !== mode;
      }
    };
  }

  function showError(message) {
    error.textContent = message;
    error.hidden = false;
  }
  function update() {
    error.hidden = true;
    settings = Object.fromEntries(inputs.map(input => [input.name, input.valueAsNumber]));
    area = frame(image, turns, settings);
    for (const input of inputs) {
      const crop = input.closest('#cover-crop');
      if (crop) {
        const edge = ['left','right'].includes(input.name) ? area.width : area.height;
        input.max = Math.max(settings[input.name], settings[input.name] + edge - minEdge);
      }
      const unit = crop ? ' px' : input.name === 'straighten' ? '°' : '%';
      input.previousElementSibling.value = input.value + unit;
      input.setAttribute('aria-valuetext', input.value + unit);
    }
    const changed = turns !== 0 || Object.values(settings).some(Boolean);
    reset.disabled = save.disabled = !changed;
    const valid = Math.min(area.width, area.height) >= minEdge;
    size.textContent = `${Math.max(0,area.width)} × ${Math.max(0,area.height)} px`;
    preview.hidden = !valid;
    cancelAnimationFrame(pendingFrame);
    if (!valid) {
      save.disabled = true;
      showError('Keep at least 20 pixels on each side. Reduce the crop or straightening angle.');
      return;
    }
    pendingFrame = requestAnimationFrame(() => {
      try { draw(preview, image, area, settings, 640); }
      catch (e) { save.disabled = true; showError(e.message); }
    });
  }

  fields.oninput = update;
  for (const button of fields.querySelectorAll('.cover-rotation button')) {
    button.onclick = () => {
      const direction = Number(button.value);
      turns = (turns + direction + 4) % 4;
      // Keep any trimmed edges attached to the image as it rotates.
      const edges = ['top','right','bottom','left'];
      edges.forEach((name, i) => {
        const input = fields.elements.namedItem(name);
        const value = settings[edges[(i - direction + 4) % 4]];
        input.max = value;
        input.value = value;
      });
      update();
    };
  }
  reset.onclick = () => {
    turns = 0;
    for (const input of inputs) input.value = 0;
    update();
  };
  save.onclick = async () => {
    error.hidden = true;
    save.disabled = reset.disabled = fields.disabled = true;
    save.textContent = 'Applying…';
    try {
      const blob = await encode(image, area, settings);
      if (signal.aborted) return;
      await apply(blob, signal);
      close();
    } catch (e) {
      if (signal.aborted) return;
      save.textContent = 'Apply changes';
      save.disabled = reset.disabled = fields.disabled = false;
      showError(e.message);
    }
  };
  size.textContent = 'Loading cover…';
  editor.showModal();
  try {
    await image.decode();
    if (signal.aborted) return;
    fields.disabled = false;
    update();
  } catch {
    size.textContent = '';
    showError('Could not load the cover. Close the editor and try again or choose another image.');
  }
}
