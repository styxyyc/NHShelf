package io.github.styxyyc.nhshelf

import org.junit.Assert.*
import org.junit.Test

class ReadingVisitTest {
    @Test fun previewSurvivesTurnsAndSeeksIncludingTheLastPage() {
        var visit = ReadingVisit(5, preview = true)
        visit = visit.turn(6).seek(99).turn(100)
        assertFalse(visit.canRecord(100, false))
        assertTrue(visit.preview)
        assertNull(visit.anchor)
        val accepted = visit.seek(5).confirm()
        assertTrue(accepted.canRecord(5, false))
        assertTrue(accepted.turn(6).canRecord(6, false))
    }

    @Test fun repeatedJumpsKeepTheFirstAnchor() {
        val original = ReadingVisit(68)
        val visit = original.seek(5).seek(10).seek(100)
        assertEquals(68, visit.anchor)
        assertFalse(visit.canRecord(100, false))
        assertEquals(original, visit.resume())
        assertEquals(original, visit.seek(68))
        assertEquals(original, original.seek(68))
    }

    @Test fun aRealTurnOrConfirmationAdoptsNewPosition() {
        val visit = ReadingVisit(68).seek(5)
        assertFalse(visit.canRecord(5, false))
        assertEquals(visit, visit.turn(5))
        assertTrue(visit.confirm().canRecord(5, false))
        assertTrue(visit.turn(6).canRecord(6, false))
        assertNull(visit.turn(4).anchor)
    }

    @Test fun noWritesForIncognitoOrUndecodedPage() {
        val here = ReadingVisit(1, preview = true).confirm()
        assertFalse(here.canRecord(1, true))
        assertFalse(here.canRecord(null, false))
        assertFalse(here.canRecord(2, false))
        assertTrue(here.canRecord(1, false))
        assertFalse(here.seek(4).turn(5).canRecord(5, true))
    }

    @Test fun failedOrLateDecodeCannotAdvanceTheCheckpoint() {
        val visit = ReadingVisit(68).seek(22).turn(23)
        assertFalse(visit.canRecord(22, false))
        assertFalse(visit.canRecord(null, false))
        assertTrue(visit.canRecord(23, false))
    }
}
