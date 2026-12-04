/** Accepted picture files and limits (next_step.md R2). The server checks the result again. */
export const AVATAR_ACCEPT = '.png,.jpg,.jpeg,.webp';
export const AVATAR_TYPES: readonly string[] = ['image/png', 'image/jpeg', 'image/webp'];
export const MAX_SOURCE_BYTES = 10 * 1024 * 1024;
const OUTPUT_SIZE = 256;
const OUTPUT_TYPE = 'image/jpeg';
const OUTPUT_QUALITY = 0.86;

export interface PreparedAvatar {
  readonly contentType: string;
  /** Base64 without the data: prefix. */
  readonly data: string;
}

/** Why a chosen file cannot be used, or null when it can. */
export function checkAvatarFile(file: File): string | null {
  if (!AVATAR_TYPES.includes(file.type)) return 'Choose a PNG, JPEG or WebP image.';
  return file.size > MAX_SOURCE_BYTES ? 'The image is larger than 10 MB.' : null;
}

function toBlob(canvas: HTMLCanvasElement): Promise<Blob> {
  return new Promise((resolve, reject) => {
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new Error('The image could not be converted.'))), OUTPUT_TYPE, OUTPUT_QUALITY);
  });
}

async function toBase64(blob: Blob): Promise<string> {
  const bytes = new Uint8Array(await blob.arrayBuffer());
  let binary = '';
  bytes.forEach((b) => { binary += String.fromCharCode(b); });
  return btoa(binary);
}

/**
 * Crops the image to a centred square and resizes it to 256 × 256 JPEG in the browser. Re-encoding drops photo
 * metadata (EXIF: GPS position, camera) and keeps the upload small.
 */
export async function prepareAvatar(file: File): Promise<PreparedAvatar> {
  const bitmap = await createImageBitmap(file);
  const side = Math.min(bitmap.width, bitmap.height);
  const canvas = document.createElement('canvas');
  canvas.width = OUTPUT_SIZE;
  canvas.height = OUTPUT_SIZE;
  const context = canvas.getContext('2d');
  if (!context) throw new Error('The image could not be processed.');
  context.fillStyle = '#ffffff'; // transparent areas become white in JPEG
  context.fillRect(0, 0, OUTPUT_SIZE, OUTPUT_SIZE);
  context.drawImage(bitmap, (bitmap.width - side) / 2, (bitmap.height - side) / 2, side, side, 0, 0, OUTPUT_SIZE, OUTPUT_SIZE);
  bitmap.close();
  return { contentType: OUTPUT_TYPE, data: await toBase64(await toBlob(canvas)) };
}
