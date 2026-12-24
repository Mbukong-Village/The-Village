import { ApiError } from '@village/client/api/types'

// What Settings → "Your data" says (SPEC.md Sprint 1, "Deleting an account").
export const ACCOUNT_TEXT = {
  heading: 'Your data',
  exportIntro: 'Get a copy of what The Village keeps about you, as a file you can open in any text editor.',
  exportButton: 'Download my data',
  exporting: 'Getting your data…',
  exported: 'Your data was downloaded as the-village-my-data.json.',
  exportFile: 'the-village-my-data.json',
  deleteIntro: 'Delete your account and everything about you. This happens at once and can\'t be undone.',
  deleteButton: 'Delete my account',
  dialogTitle: 'Delete your account?',
  removed: 'Removed: your account, profile, children, groups, likes, pictures, videos, and anything you posted that wasn\'t published.',
  kept: 'Kept: your published posts and comments, shown as "Former member" so conversations still make sense. Sessions you host are cancelled.',
  passwordLabel: 'Your password',
  passwordMissing: 'Enter your password to delete your account.',
  confirm: 'Delete my account',
  deleting: 'Deleting…',
  deletedNotice: 'Your account has been deleted. Thank you for being part of The Village.',
}

export function exportError(err: unknown): string {
  if (err instanceof ApiError && err.status === 429) return 'You can download your data once an hour. Try again later.'
  return "We couldn't get your data just now. Try again."
}

export function deleteError(err: unknown): string {
  if (err instanceof ApiError) {
    switch (err.title) {
      case 'PasswordIncorrect': return "That password isn't right."
      case 'LockedOut': return 'Too many wrong passwords. Try again in 15 minutes.'
      case 'AdminListed': return "Admin accounts can't be deleted here. Ask the owner to take your email off the Admin list first."
      case 'StorageUnavailable': return "We couldn't remove your pictures just now, so your account hasn't been deleted. Try again later."
    }
  }
  return "We couldn't delete your account just now. Try again."
}
