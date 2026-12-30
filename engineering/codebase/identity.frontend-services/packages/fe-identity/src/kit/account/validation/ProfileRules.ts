import { IdentityErrorCodeConstants, type ProfilePictureRulesDto } from '../../../contracts';

/** The longest name the service keeps; a longer one answers `DisplayNameTooLong`. */
export const displayNameMaxLength = 120;

/** Names what is wrong with a picture, as the identity code the service answers for it. */
export type PictureIssue =
  | typeof IdentityErrorCodeConstants.pictureTooLarge
  | typeof IdentityErrorCodeConstants.pictureUnsupportedType
  | typeof IdentityErrorCodeConstants.pictureTooSmall
  | typeof IdentityErrorCodeConstants.pictureTooBig
  | typeof IdentityErrorCodeConstants.pictureUnreadable;

/** The width and height of a decoded picture, in pixels. */
export interface PictureSize {
  readonly width: number;
  readonly height: number;
}

/** Reads a picture's size; `null` without a decoder here, a rejection when it is no picture. */
export type PictureSizeReader = (picture: Blob) => Promise<PictureSize | null>;

/** Decodes the picture with `createImageBitmap` where the browser has it, and lets the bitmap go at once. */
export const readPictureSize: PictureSizeReader = async (picture) => {
  if (typeof globalThis.createImageBitmap !== 'function') return null;
  const bitmap = await globalThis.createImageBitmap(picture);
  try {
    return { width: bitmap.width, height: bitmap.height };
  } finally {
    bitmap.close?.();
  }
};

/** Checks a picture's declared type and size against `rules`, as the service does; `null` when both fit. */
export function pictureFileIssue(picture: Blob, rules: ProfilePictureRulesDto): PictureIssue | null {
  const type = picture.type.toLowerCase();
  if (type !== '' && !rules.acceptedTypes.some((accepted) => accepted.toLowerCase() === type)) {
    return IdentityErrorCodeConstants.pictureUnsupportedType;
  }
  if (picture.size === 0) return IdentityErrorCodeConstants.pictureUnreadable;
  return picture.size > rules.maxBytes ? IdentityErrorCodeConstants.pictureTooLarge : null;
}

/** Checks a picture before it is sent: type, size and decoded sides; `null` when it fits. */
export async function inspectPicture(
  picture: Blob,
  rules: ProfilePictureRulesDto,
  readSize: PictureSizeReader = readPictureSize,
): Promise<PictureIssue | null> {
  const fileIssue = pictureFileIssue(picture, rules);
  if (fileIssue) return fileIssue;
  let size: PictureSize | null;
  try {
    size = await readSize(picture);
  } catch {
    return IdentityErrorCodeConstants.pictureUnreadable;
  }
  if (!size) return null;
  if (Math.min(size.width, size.height) < rules.minDimension) return IdentityErrorCodeConstants.pictureTooSmall;
  return Math.max(size.width, size.height) > rules.maxDimension ? IdentityErrorCodeConstants.pictureTooBig : null;
}
