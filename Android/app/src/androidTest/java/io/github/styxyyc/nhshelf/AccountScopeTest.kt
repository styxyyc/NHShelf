package io.github.styxyyc.nhshelf

import android.content.Context
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.util.UUID

@RunWith(AndroidJUnit4::class)
class AccountScopeTest {
    @Test fun independentEncryptedCredentialsAndLibraries() {
        val context=InstrumentationRegistry.getInstrumentation().targetContext
        val name="qa-"+UUID.randomUUID()
        val a=Profile((Long.MAX_VALUE/2)+System.nanoTime(),"First")
        val b=Profile(a.id+1,"Second")
        val user=Accounts(context,name)
        val guest=ShelfSpace(context,null)
        val first=ShelfSpace(context,a.id)
        val second=ShelfSpace(context,b.id)
        val secret=UUID.randomUUID().toString()
        try {
            user.connect(a,secret)
            user.connect(b,secret+"-alt")
            user.activate(a)
            assertEquals(a,Accounts(context,name).current)
            assertFalse(context.getSharedPreferences(name,Context.MODE_PRIVATE).all.toString().contains(secret))
            user.activate(b)
            assertEquals(b,Accounts(context,name).current)
            assertEquals(secret,user.access(a))
            assertEquals(secret+"-alt",user.access(b))
            assertEquals(3,setOf(first.files,second.files,guest.files).size)
            assertEquals(3,setOf(first.settings,second.settings,guest.settings).size)
            val book=Book("site-12","Sample",10,page=5)
            ShelfDatabase(context,first.database).use {it.add(book);assertEquals(book,it.books().single())}
            ShelfDatabase(context,second.database).use {assertTrue(it.books().isEmpty())}
            user.remove(b)
            assertNull(Accounts(context,name).current)
            assertThrows(ReadingError::class.java){user.access(b)}
            assertEquals(secret,Accounts(context,name).access(a))
        } finally {
            for(p in listOf(a,b)) user.remove(p)
            context.deleteSharedPreferences(name)
            for(space in listOf(first,second)) {
                context.deleteDatabase(space.database)
                space.cache.delete()
                space.files.delete()
            }
        }
    }
}
