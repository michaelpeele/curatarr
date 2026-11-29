// TMDB genre names used wherever the UI shows a genre id from metadata.
// Rules and grid filters store numeric ids, so this is the one place that
// turns them back into something readable. TV-only genres are included; the
// rule builder filters its list to the library's media type.
export const GENRE_NAMES: Record<number, string> = {
  28: "Action",
  10759: "Action & Adventure",
  12: "Adventure",
  16: "Animation",
  35: "Comedy",
  80: "Crime",
  99: "Documentary",
  18: "Drama",
  10751: "Family",
  14: "Fantasy",
  36: "History",
  27: "Horror",
  10762: "Kids",
  10402: "Music",
  9648: "Mystery",
  10763: "News",
  10764: "Reality",
  10749: "Romance",
  878: "Sci-Fi",
  10765: "Sci-Fi & Fantasy",
  10766: "Soap",
  10767: "Talk",
  10770: "TV Movie",
  53: "Thriller",
  10752: "War",
  10768: "War & Politics",
  37: "Western",
};

/** Never hide a genre just because the table is stale. */
export function genreName(id: number): string {
  return GENRE_NAMES[id] ?? `Genre ${id}`;
}

/** TV-only ids, so a Movie library isn't offered Soap/Talk/Reality. */
const TV_ONLY_GENRES = new Set([10759, 10762, 10763, 10764, 10765, 10766, 10767, 10768]);

export function genreAllowedFor(mediaType: string, id: number): boolean {
  return mediaType === "Movie" ? !TV_ONLY_GENRES.has(id) : true;
}
