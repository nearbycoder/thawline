mergeInto(LibraryManager.library, {
  // Flush Application.persistentDataPath (IndexedDB) after a save so progress survives a reload.
  ThawlineSyncFs: function () {
    if (typeof FS !== 'undefined' && FS.syncfs) {
      FS.syncfs(false, function (err) { if (err) console.warn('Thawline save sync failed', err); });
    }
  }
});
