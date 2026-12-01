/** Who is signed in (IdentityController.MetaInfo and Me). */
export interface MetaInfoResponse {
  isSysAdmin: boolean,
  isCommissioner: boolean,
  /** Writes the blog without being league staff. */
  isWriter: boolean,
  isPlayer: boolean,
  displayName: string,
  userID: number,
}
