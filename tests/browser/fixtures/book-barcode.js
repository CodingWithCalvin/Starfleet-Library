// Paint a retail barcode, including its quiet zones, for camera-stream tests.
export function drawBookBarcode(canvas, code, supplement = '', format = '') {
  const left = ['0001101', '0011001', '0010011', '0111101', '0100011',
    '0110001', '0101111', '0111011', '0110111', '0001011'];
  const right = left.map(bits => [...bits].map(bit => bit === '0' ? '1' : '0').join(''));
  const even = right.map(bits => [...bits].reverse().join(''));
  const digits = (text, parity) => [...text].map((digit, i) =>
    (parity[i] === 'G' ? even : parity[i] === 'R' ? right : left)[Number(digit)]).join('');
  let bars;
  if (format === 'upc_e') {
    const systemZeroParity = ['GGGLLL','GGLGLL','GGLLGL','GGLLLG','GLGGLL',
      'GLLGGL','GLLLGG','GLGLGL','GLGLLG','GLLGLG'];
    let parity = systemZeroParity[Number(code[7])];
    if (code[0] === '1') parity = [...parity].map(p => p === 'G' ? 'L' : 'G').join('');
    bars = '101' + digits(code.slice(1, 7), parity) + '010101';
  } else if (code.length === 8) {
    bars = '101' + digits(code.slice(0, 4), 'LLLL') + '01010' + digits(code.slice(4), 'RRRR') + '101';
  } else {
    const ean = code.length === 12 ? '0' + code : code;
    const eanParity = ['LLLLLL','LLGLGG','LLGGLG','LLGGGL','LGLLGG',
      'LGGLLG','LGGGLL','LGLGLG','LGLGGL','LGGLGL'];
    bars = '101' + digits(ean.slice(1, 7), eanParity[Number(ean[0])]) +
      '01010' + digits(ean.slice(7), 'RRRRRR') + '101';
  }
  if (supplement) {
    let parity;
    if (supplement.length === 2) parity = ['LL','LG','GL','GG'][Number(supplement) % 4];
    else {
      const checksum = [...supplement].reduce((n, ch, i) => n + Number(ch) * (i % 2 === 0 ? 3 : 9), 0) % 10;
      parity = ['GGLLL','GLGLL','GLLGL','GLLLG','LGGLL','LLGGL','LLLGG','LGLGL','LGLLG','LLGLG'][checksum];
    }
    bars += '0000000001011' + [...supplement].map((digit, i) => digits(digit, parity[i])).join('01');
  }
  canvas.width = (bars.length + 28) * 4;
  canvas.height = 240;
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = '#fff';
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.fillStyle = '#000';
  [...bars].forEach((bit, i) => { if (bit === '1') ctx.fillRect((14 + i) * 4, 50, 4, 140); });
  return canvas;
}
