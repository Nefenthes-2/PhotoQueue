/-
Два исполнителя. Общий готовый хвост при ограниченных длительностях.
В первой части достаточно всего трёх положительных длительностей.
Если начальные моменты освобождения в сумме совпадают, но их распределение
различается, разность сумм стартов на общем хвосте не ограничена сверху.
Условие касается произвольно длинных конечных хвостов. Это утверждение
о худшем случае, а не о вероятности таких последовательностей.
Далее рассмотрены конечные наборы, округление и общие границы L, U.
Проверено в Lean 4.36.0, только Init и целочисленная арифметика.
-/
import Init

namespace Bounded

/-
  x, y — неотрицательные разности между поздним и ранним моментами
  освобождения. После назначения длительности p разность равна |x-p|.
-/
def gap (x p : Int) : Int := max (x-p) (p-x)

def drift (x y : Int) : List Int → Int
  | [] => 0
  | p::q => (x-y) + drift (gap x p) (gap y p) q

def cost (a b : Int) : List Int → Int
  | [] => 0
  | p::q => a + cost (min (a+p) b) (max (a+p) b) q

theorem drift_cost {a b c d : Int} (balance : a+b=c+d) (q : List Int) :
    2*(cost c d q - cost a b q) = drift (b-a) (d-c) q := by
   induction q generalizing a b c d with
   | nil => simp [cost,drift]
   | cons p q ih =>
     have h := ih (a:=min (a+p) b) (b:=max (a+p) b) (c:=min (c+p) d)
       (d:=max (c+p) d) (by omega)
     have h1 : max (a+p) b-min (a+p) b = gap (b-a) p := by unfold gap; omega
     have h2 : max (c+p) d-min (c+p) d = gap (d-c) p := by unfold gap; omega
     rw [h1,h2] at h
     rw [cost,cost,drift]
     omega

/-- Допускаются всего три длительности. -/
def Allowed (L U : Int) (q : List Int) : Prop :=
   ∀ p ∈ q, p=L ∨ p=U ∨ p=U-L

theorem prepend {p L U : Int} {q : List Int}
    (h : p=L ∨ p=U ∨ p=U-L) (ok : Allowed L U q) : Allowed L U (p::q) := by
   intro i hi
   rcases List.mem_cons.mp hi with rfl|hin
   · exact h
   · exact ok i hin

theorem up {x y L U : Int} (low : 0 < L)
    (hx : 0 ≤ x) (xu : x ≤ U-L) (hy : 0 ≤ y) (yu : y ≤ U-L) (q : List Int) :
    drift x y ((U-L)::U::L::q) = (x-y) + drift x y q := by
   have path : ∀ g : Int, 0 ≤ g → g ≤ U-L →
      gap g (U-L)=U-L-g ∧ gap (U-L-g) U=L+g ∧ gap (L+g) L=g := by
        intro g a b
        unfold gap
        omega
   obtain ⟨a,b,c⟩ := path x hx xu
   obtain ⟨d,e,f⟩ := path y hy yu
   rw [drift,a,d,drift,b,e,drift,c,f]
   omega

theorem down {x y L U : Int} (low : 0 < L)
    (hx : 0 ≤ x) (xu : x ≤ U-L) (hy : 0 ≤ y) (yu : y ≤ U-L) (q : List Int) :
    drift x y (U::L::(U-L)::q) = (y-x) + drift x y q := by
   have path : ∀ g : Int, 0 ≤ g → g ≤ U-L →
      gap g U=U-g ∧ gap (U-g) L=U-L-g ∧ gap (U-L-g) (U-L)=g := by
        intro g a b
        unfold gap
        omega
   obtain ⟨a,b,c⟩ := path x hx xu
   obtain ⟨d,e,f⟩ := path y hy yu
   rw [drift,a,d,drift,b,e,drift,c,f]
   omega

theorem repeat_three {x y L U : Int} (low : 0 < L)
    (hx : 0 ≤ x) (xu : x ≤ U-L) (hy : 0 ≤ y) (yu : y ≤ U-L)
    (different : x ≠ y) (n : Nat) :
    ∃ q, Allowed L U q ∧ (n:Int) ≤ drift x y q ∧ q.length=3*n := by
   induction n with
   | zero => exact ⟨[],by simp [Allowed],by simp [drift],rfl⟩
   | succ n ih =>
     obtain ⟨q,hq,v,len⟩ := ih
     by_cases h : y < x
     · refine ⟨(U-L)::U::L::q,prepend (by simp) (prepend (by simp) (prepend (by simp) hq)),?_,?_⟩
       · rw [up low hx xu hy yu]
         omega
       · simp [len]; omega
     · refine ⟨U::L::(U-L)::q,prepend (by simp) (prepend (by simp) (prepend (by simp) hq)),?_,?_⟩
       · rw [down low hx xu hy yu]
         omega
       · simp [len]; omega

theorem distinct_next {x y p : Int} (ne : x ≠ y) (avoid : x+y ≠ p+p) :
    gap x p ≠ gap y p := by unfold gap; omega

def Escapes (L U x y : Int) : Prop :=
   ∀ M : Int, ∃ q, Allowed L U q ∧ M < drift x y q

theorem once {L U x y p : Int} (hp : p=L ∨ p=U ∨ p=U-L)
    (esc : Escapes L U (gap x p) (gap y p)) : Escapes L U x y := by
   intro M
   obtain ⟨q,hq,e⟩ := esc (M-(x-y))
   exact ⟨p::q,prepend hp hq,by rw [drift]; omega⟩

theorem middle {L U x y : Int} (low : 0 < L)
    (hx : 0 ≤ x) (xu : x ≤ U-L) (hy : 0 ≤ y) (yu : y ≤ U-L)
    (ne : x ≠ y) : Escapes L U x y := by
   intro M
   obtain ⟨q,hq,g,_⟩ := repeat_three low hx xu hy yu ne (M.toNat+1)
   exact ⟨q,hq,by omega⟩

theorem reduce_once {L U x y : Int} (low : 0 < L) (wide : 2*L < U)
    (hx : 0 ≤ x) (xu : x ≤ U) (hy : 0 ≤ y) (yu : y ≤ U)
    (ne : x ≠ y) : Escapes L U x y := by
   by_cases e : x+y = L+L
   · apply once (p:=U-L) (by simp)
     apply middle low _ _ _ _ (distinct_next ne (by omega)) <;> unfold gap <;> omega
   · apply once (p:=L) (by simp)
     apply middle low _ _ _ _ (distinct_next ne e) <;> unfold gap <;> omega

theorem gap_limit {x L U : Int} (low : 0 < L) (hx : 0 ≤ x)
    (n : Nat) (v : x ≤ U+(n:Int)+1) {p : Int} (hp : L ≤ p) (hp' : p ≤ U) :
    0 ≤ gap x p ∧ gap x p ≤ U+(n:Int) := by
   unfold gap
   omega

theorem reduce_both {L U x y : Int} (low : 0 < L) (wide : 2*L < U)
    (hx : 0 ≤ x) (hy : 0 ≤ y) (ne : x ≠ y)
    (n : Nat) (xu : x ≤ U+(n:Int)) (yu : y ≤ U+(n:Int)) : Escapes L U x y := by
   induction n generalizing x y with
   | zero => exact reduce_once low wide hx (by omega) hy (by omega) ne
   | succ n ih =>
     have takeStep : ∀ p : Int, (p=L ∨ p=U) → x+y ≠ p+p → Escapes L U x y := by
       intro p hp avoid
       have h1 := gap_limit (L:=L) (U:=U) low hx n (by omega) (p:=p) (by omega) (by omega)
       have h2 := gap_limit (L:=L) (U:=U) low hy n (by omega) (p:=p) (by omega) (by omega)
       apply once (p:=p) (by omega)
       exact ih h1.1 h2.1 (distinct_next ne avoid) h1.2 h2.2
     by_cases e : x+y=L+L
     · exact takeStep U (by simp) (by omega)
     · exact takeStep L (by simp) e

theorem bounded_horizon {a b c d L U : Int} (low : 0 < L) (wide : 2*L < U)
    (f : a ≤ b) (p : c ≤ d) (balance : a+b=c+d) (diff : a ≠ c ∨ b ≠ d)
    (M : Int) :
    ∃ q, Allowed L U q ∧ M < cost c d q - cost a b q := by
   have h := reduce_both low wide (x:=b-a) (y:=d-c) (by omega) (by omega) (by omega)
     ((b-a).toNat+(d-c).toNat) (by omega) (by omega)
   obtain ⟨q,hq,v⟩ := h (2*M)
   have cmp := drift_cost balance q
   exact ⟨q,hq,by omega⟩

theorem only_if_equal {a b c d L U : Int} (low : 0 < L) (wide : 2*L < U)
    (f : a ≤ b) (p : c ≤ d) (balance : a+b=c+d) (M : Int) :
    (∀ q, Allowed L U q → cost c d q - cost a b q ≤ M) ↔
       0 ≤ M ∧ a=c ∧ b=d := by
   constructor
   · intro h
     have z := h [] (by simp [Allowed])
     simp only [cost] at z
     by_cases eq : a=c ∧ b=d
     · exact ⟨by omega,eq⟩
     obtain ⟨q,hq,hb⟩ := bounded_horizon low wide f p balance (by omega) M
     have h' := h q hq
     omega
   · rintro ⟨nn,rfl,rfl⟩ q _
     omega

theorem small_photos {a b c d : Int} (f : a ≤ b) (p : c ≤ d) (balance : a+b=c+d)
    (M : Int) :
    (∀ q, Allowed 80 220 q → cost c d q - cost a b q ≤ M) ↔
       0 ≤ M ∧ a=c ∧ b=d :=
  only_if_equal (by decide) (by decide) f p balance M

theorem example_cycle :
    cost (0:Int) 100 [140,220,80] - cost (40:Int) 60 [140,220,80] = -40 ∧
    cost (0:Int) 100 [220,80,140] - cost (40:Int) 60 [220,80,140] = 40 := by decide

def repeatBlock (block : List Int) : Nat → List Int
 | 0 => []
 | n+1 => block ++ repeatBlock block n

def finish (a b : Int) : List Int → Int × Int
 | [] => (a,b)
 | p::q => finish (min (a+p) b) (max (a+p) b) q

theorem example_group :
    cost 0 100 [220,120,80] = 320 ∧
    cost 0 100 [120,220,80] = 220 ∧
    finish 0 100 [220,120,80] = (220,300) ∧
    finish 0 100 [120,220,80] = (200,320) := by decide

theorem example_reversal :
   let f : List Int := [220,120,80]
   let p : List Int := [120,220,80]
   let harmful := repeatBlock [220,80,140] 6
   let useful := repeatBlock [140,220,80] 6
   cost 0 100 (p++harmful) - cost 0 100 (f++harmful) = 20 ∧
   cost 0 100 (p++useful) - cost 0 100 (f++useful) = -220 := by decide

/-
  Для конечного горизонта каждый шаг может иметь свой набор допустимых
  длительностей. Первый элемент меню делает максимум непустым.
-/
structure Menu where
   head : Int
   rest : List Int

def permits (m : Menu) (p : Int) : Prop := p ∈ m.head::m.rest

inductive Fits : List Menu → List Int → Prop
 | nil : Fits [] []
 | cons {m : Menu} {p : Int} {ms : List Menu} {q : List Int}
     (ok : permits m p) (tail : Fits ms q) : Fits (m::ms) (p::q)

def choose (f : Int → Int) (a : Int) : List Int → Int
 | [] => f a
 | b::bs => max (f b) (choose f a bs)

theorem extremum (f : Int → Int) (a : Int) (bs : List Int) :
   (∀ i ∈ a::bs, f i ≤ choose f a bs) ∧
   (∃ i ∈ a::bs, f i = choose f a bs) := by
   induction bs with
   | nil => simp [choose]
   | cons b bs ih =>
     rw [choose]
     constructor
     · intro i hi
       by_cases eq : i=b
       · subst i; omega
       · have mem : i ∈ a::bs := by simpa [eq] using hi
         have h := ih.1 i mem
         omega
     · by_cases larger : choose f a bs ≤ f b
       · exact ⟨b,by simp,by omega⟩
       · obtain ⟨i,hi,he⟩ := ih.2
         exact ⟨i,by simp at hi ⊢; grind,by omega⟩

def worst (x y : Int) : List Menu → Int
 | [] => 0
 | m::ms => x-y + choose (fun p => worst (gap x p) (gap y p) ms) m.head m.rest

theorem dp_bound (x y : Int) {ms : List Menu} {q : List Int} (fit : Fits ms q) :
    drift x y q ≤ worst x y ms := by
  induction fit generalizing x y with
  | nil => simp [drift,worst]
  | @cons m p ms q ok _ ih =>
    have cap := (extremum (fun p => worst (gap x p) (gap y p) ms) m.head m.rest).1 p ok
    have old := ih (gap x p) (gap y p)
    rw [drift,worst]
    exact Int.add_le_add (Int.le_refl _) (Int.le_trans old cap)

theorem dp_attained (x y : Int) (ms : List Menu) :
    ∃ q, Fits ms q ∧ drift x y q = worst x y ms := by
  induction ms generalizing x y with
  | nil => exact ⟨[],.nil,rfl⟩
  | cons m ms ih =>
    obtain ⟨p,hp,e⟩ := (extremum (fun p => worst (gap x p) (gap y p) ms) m.head m.rest).2
    obtain ⟨q,hq,h⟩ := ih (gap x p) (gap y p)
    refine ⟨p::q, .cons hp hq, ?_⟩
    rw [drift,worst,h,e]

theorem dp_safe {a b c d : Int} (balance : a+b=c+d) (ms : List Menu) (gain : Int) :
    worst (b-a) (d-c) ms ≤ 2*gain ↔
      ∀ q, Fits ms q → cost c d q - cost a b q ≤ gain := by
   constructor
   · intro t q fit
     have h := dp_bound (b-a) (d-c) fit
     have e := drift_cost balance q
     omega
   · intro t
     obtain ⟨q,hq,h⟩ := dp_attained (b-a) (d-c) ms
     have e := drift_cost balance q
     have k := t q hq
     omega

theorem dp_expand (x y : Int) {ms ns : List Menu}
    (incl : ∀ q, Fits ms q → Fits ns q) :
    worst x y ms ≤ worst x y ns := by
   obtain ⟨q,hq,h⟩ := dp_attained x y ms
   rw [← h]
   exact dp_bound x y (incl _ hq)

def small : Menu := ⟨80,[140,220]⟩
def mixed : Menu := ⟨80,[140,220,800,1800]⟩

theorem small3 : worst 80 120 [small,small,small] = 40 := by decide
theorem small6 : worst 80 120 (List.replicate 6 small) = 80 := by decide
theorem mixed_bound :
   cost 200 320 [800,80,80,80,80,80,80,80] -
     cost 220 300 [800,80,80,80,80,80,80,80] = 120 := by decide

/-
  Дискретизация. Ошибка в длительности на позиции i может затронуть
  только H-i более поздних стартов. В расчёте используются целые тики.
-/
inductive Close : List Int → List Int → List Int → Prop
 | nil : Close [] [] []
 | cons {x y e : Int} {xs ys es : List Int}
       (h : x-y ≤ e) (h' : y-x ≤ e) (tail : Close xs ys es) :
       Close (x::xs) (y::ys) (e::es)

def pad (a : Int) : List Int → Int
 | [] => 0
 | e::es => a + pad (a+e) es

theorem close_gap {x x' p p' a e : Int}
    (l : x-x' ≤ a) (r : x'-x ≤ a) (g : p-p' ≤ e) (h : p'-p ≤ e) :
    gap x p - gap x' p' ≤ a+e ∧ gap x' p' - gap x p ≤ a+e := by
   unfold gap
   omega

theorem close_cost {ps qs es : List Int} (dist : Close ps qs es)
    {x x' y y' a : Int} (l : x-x' ≤ a) (r : x'-x ≤ a)
    (u : y-y' ≤ a) (v : y'-y ≤ a) :
    drift x y ps - drift x' y' qs ≤ 2*pad a es := by
  induction dist generalizing x x' y y' a with
  | nil => simp [drift,pad]
  | cons h h' _ ih =>
    obtain ⟨lx,rx⟩ := close_gap l r h h'
    obtain ⟨ly,ry⟩ := close_gap u v h h'
    have hnext := ih lx rx ly ry
    rw [drift,drift,pad]
    omega

theorem discretize {a b c d : Int} (bal : a+b=c+d)
    {q : List Int} {ms : List Menu} {eps : List Int}
    (cover : ∃ grid, Fits ms grid ∧ Close q grid eps) :
    2*(cost c d q - cost a b q) ≤ worst (b-a) (d-c) ms + 2*pad 0 eps := by
   obtain ⟨grid,fit,dist⟩ := cover
   have h := close_cost dist (x:=b-a) (x':=b-a) (y:=d-c) (y':=d-c) (a:=0)
     (by omega) (by omega) (by omega) (by omega)
   have cmp := dp_bound (b-a) (d-c) fit
   have e := drift_cost bal q
   omega

theorem last_free : pad 0 [2,0,1,1000] = 7 := by decide

/-
  Общие границы L и U, целые тики. Для двух соседних значений разрыва
  знак z кодирует, какое из значений больше. За положительный шаг
  расходуется не меньше L, за отрицательный можно получить не больше U.
-/
def Band (L U : Int) (q : List Int) : Prop := ∀ p ∈ q, L ≤ p ∧ p ≤ U

def pos (z : Int) : Int := if 0 < z then 1 else 0
def turn (z p : Int) : Int := if 0 < z then z-p else z+p

def positives (z : Int) : List Int → Int
 | [] => 0
 | p::q => pos z + positives (turn z p) q

def code (x y : Int) : Int := if y < x then x else -x

theorem unit_step {x y : Int} (a : 0 ≤ x) (b : 0 ≤ y)
    (u : x-y=1 ∨ y-x=1) (p : Int) :
    (gap x p - gap y p = 1 ∨ gap y p - gap x p = 1) ∧
    code (gap x p) (gap y p) = turn (code x y) p ∧ x-y=2*pos (code x y)-1 := by
   unfold code gap turn pos
   split <;> split <;> split <;> omega

theorem unit_drift {x y : Int} (a : 0 ≤ x) (b : 0 ≤ y)
    (u : x-y=1 ∨ y-x=1) (q : List Int) :
    drift x y q = 2*positives (code x y) q - q.length := by
   induction q generalizing x y with
   | nil => simp [drift,positives]
   | cons p q ih =>
     obtain ⟨step,eq,v⟩ := unit_step a b u p
     have next := ih (by unfold gap; omega) (by unfold gap; omega) step
     rw [eq] at next
     rw [drift,positives,List.length_cons]
     omega

theorem count_upper {q : List Int} {L U z k : Int}
    (l : 0 < L) (u : L ≤ U) (fit : Band L U q)
    (hk : 0 ≤ k) (check : z + ((q.length:Int)-1)*U ≤ k*(L+U)) :
    positives z q ≤ k := by
   induction q generalizing z k with
   | nil => exact hk
   | cons p q ih =>
     have hp := fit p (by simp)
     have rest : Band L U q := fun i hi => fit i (by simp [hi])
     simp only [List.length_cons,Int.natCast_add,Int.natCast_one,Int.add_sub_cancel] at check
     rw [positives]
     by_cases h : 0 < z
     · have hq : (0:Int) ≤ q.length*U := Int.mul_nonneg (by omega) (by omega)
       have kpos : 0 < k := by
         by_cases zero : k=0
         · rw [zero,Int.zero_mul] at check
           omega
         · omega
       have hc : z-p+((q.length:Int)-1)*U ≤ (k-1)*(L+U) := by
         rw [Int.sub_mul, Int.sub_mul, Int.one_mul, Int.one_mul]
         omega
       have next := ih (k:=k-1) (z:=z-p) rest (by omega) hc
       simp only [turn,pos,ite_eq_left h]
       omega
     · have hc : z+p+((q.length:Int)-1)*U ≤ k*(L+U) := by
         rw [Int.sub_mul,Int.one_mul]
         omega
       have next := ih rest hk hc
       simp only [turn,pos,ite_eq_right h]
       omega

theorem chain (x y z : Int) (q : List Int) :
    drift x z q = drift x y q + drift y z q := by
   induction q generalizing x y z with
   | nil => simp [drift]
   | cons p q ih =>
     have v := ih (gap x p) (gap y p) (gap z p)
     rw [drift,drift,drift]
     omega

theorem count_band {q : List Int} {L U x y k : Int}
    (l : 0 < L) (u : L ≤ U) (fit : Band L U q)
    (a : 0 ≤ x) (b : 0 ≤ y)
    (hk : 0 ≤ k) (check : code x y + ((q.length:Int)-1)*U ≤ k*(L+U)) :
    drift x y q ≤ (2*k - q.length) * max (x-y) (y-x) := by
   have go : ∀ n : Nat, ∀ x y : Int, 0 ≤ x → 0 ≤ y →
       max (x-y) (y-x) = (n:Int) →
       code x y + ((q.length:Int)-1)*U ≤ k*(L+U) →
       drift x y q ≤ (2*k-q.length) * n := by
     intro n
     induction n with
     | zero =>
       intro r s _ _ len _
       have h : r=s := by omega
       subst s
       have z := chain r r r q
       simp only [Int.natCast_zero, Int.mul_zero]
       omega
     | succ n ih =>
       intro r s ar bs len bound
       let w := if s<r then r-1 else r+1
       have wn : 0 ≤ w := by unfold w; split <;> omega
       have unit : r-w=1 ∨ w-r=1 := by unfold w; split <;> omega
       have len' : max (w-s) (s-w) = (n:Int) := by unfold w; split <;> omega
       have small : code w s ≤ code r s := by unfold code w; split <;> split <;> omega
       have same : code r w = code r s := by unfold code w; split <;> split <;> omega
       have next := ih w s wn bs len' (by omega)
       have up := count_upper l u fit hk bound
       have part := unit_drift ar wn unit q
       rw [same] at part
       rw [chain r w s q,Int.natCast_add,Int.natCast_one,Int.mul_add,Int.mul_one]
       omega
   have e : 0 ≤ max (x-y) (y-x) := by omega
   have h := go (max (x-y) (y-x)).toNat x y a b (by omega) check
   simpa [Int.toNat_of_nonneg e] using h

theorem upto_thirteen {q : List Int} (fit : Band 80 220 q) (len : q.length ≤ 13) :
    cost 200 320 q - cost 220 300 q ≤ 100 := by
   let k := ((q.length:Int)+5)/2
   have h := count_band (x:=80) (y:=120) (k:=k) (by decide) (by decide) fit
      (by decide) (by decide) (by unfold k; omega)
      (by rw [show code 80 120 = -80 by decide]; unfold k; omega)
   have b := drift_cost (a:=220) (b:=300) (c:=200) (d:=320) (by decide) q
   change 2*(cost 200 320 q - cost 220 300 q) = drift 80 120 q at b
   change _ ≤ (2*k - q.length)*40 at h
   unfold k at h
   omega

theorem upto_seven {q : List Int} (fit : Band 80 1800 q) (len : q.length ≤ 7) :
    cost 200 320 q - cost 220 300 q ≤ 100 := by
   let k := ((q.length:Int)+5)/2
   have h := count_band (x:=80) (y:=120) (k:=k) (by decide) (by decide) fit
      (by decide) (by decide) (by unfold k; omega)
      (by rw [show code 80 120 = -80 by decide]; unfold k; omega)
   have b := drift_cost (a:=220) (b:=300) (c:=200) (d:=320) (by decide) q
   change 2*(cost 200 320 q - cost 220 300 q) = drift 80 120 q at b
   change _ ≤ (2*k - q.length)*40 at h
   unfold k at h
   omega

theorem fourteen :
   let q : List Int := [200,80,80,200,80,80,220,80,80,80,220,80,80,80]
   q.length=14 ∧ Band 80 220 q ∧ cost 200 320 q - cost 220 300 q = 120 := by
   simp only [Band]
   refine ⟨by decide,?_,by decide⟩
   intro i hi
   simp at hi
   omega

/-
  Для трёх указанных длительностей допускаются не все переходы между
  соседними разрывами. Таблица задаёт потенциал B(x,y). На каждом шаге
  3*(x-y)/40 ≤ 1 + B(x,y) - B(x',y'). При совпадении разрывов B=0.
  Весь сертификат проверяется конечным вычислением внутри ядра Lean.
-/
def table : List ((Int × Int) × Int) :=
  [((80,120),2),((0,40),4),((60,20),4),((140,100),6),
   ((80,40),6),((220,180),8),((20,60),2),((160,200),0),
   ((60,100),4),((140,180),2),((120,80),4),((200,160),6),
   ((160,120),8),((40,0),2),((100,140),0),((40,80),0),
   ((180,220),0),((100,60),2),((180,140),4),((120,160),0)]

def State (x y v : Int) : Prop :=
   (x=y ∧ v=0) ∨ ((x,y),v) ∈ table

def certifies (x y v p : Int) : Bool :=
   let a := gap x p
   let b := gap y p
   let d := (x-y)/40
   (x-y == 40*d) &&
     (((a == b) && decide (3*d ≤ 1+v)) ||
       table.any (fun s => s.1 == (a,b) && decide (3*d + s.2 ≤ 1+v)))

set_option maxHeartbeats 1500000 in
theorem finite_certificate :
   table.all (fun s => [80,140,220].all
      (fun p => certifies s.1.1 s.1.2 s.2 p)) = true := by decide

theorem cert_step {x y v p : Int} (state : State x y v) (hp : p=80 ∨ p=220 ∨ p=220-80) :
    ∃ w d : Int, State (gap x p) (gap y p) w ∧ x-y=40*d ∧ 3*d+w ≤ 1+v := by
   rcases state with ⟨eq,b⟩|mem
   · exact ⟨0,0,.inl ⟨by rw [eq],rfl⟩,by omega,by omega⟩
   have h := List.all_eq_true.mp (List.all_eq_true.mp finite_certificate _ mem) p (by simp; omega)
   change certifies x y v p = true at h
   simp only [certifies,Bool.and_eq_true,Bool.or_eq_true,beq_iff_eq,
      decide_eq_true_eq,List.any_eq_true] at h
   rcases h with ⟨eq,⟨he,hv⟩|⟨⟨⟨a,b⟩,w⟩,hw,he,hv⟩⟩
   · exact ⟨0,(x-y)/40,.inl ⟨he,rfl⟩,eq,by omega⟩
   · change (a,b) = (gap x p, gap y p) at he
     rw [he] at hw
     exact ⟨w,(x-y)/40,.inr hw,eq,hv⟩

theorem cert_all {x y v : Int} {q : List Int} (state : State x y v) (ok : Allowed 80 220 q) :
    ∃ w : Int, drift x y q = 40*w ∧ 3*w ≤ q.length+v := by
   induction q generalizing x y v with
   | nil =>
     have nn : 0 ≤ v := by
       rcases state with ⟨_,rfl⟩|mem
       · decide
       · have e : table.all (fun s => decide (0 ≤ s.2)) = true := by decide
         exact of_decide_eq_true (List.all_eq_true.mp e _ mem)
     exact ⟨0,rfl,by omega⟩
   | cons p q ih =>
     obtain ⟨v',d,s,he,lim⟩ := cert_step state (ok p (by simp))
     obtain ⟨w,hw,hu⟩ := ih s (fun u h => ok u (by simp [h]))
     refine ⟨d+w,?_,?_⟩
     · rw [drift]; omega
     · rw [List.length_cons]; omega

theorem upto_fifteen {q : List Int} (fit : Allowed 80 220 q) (len : q.length ≤ 15) :
    cost 200 320 q - cost 220 300 q ≤ 100 := by
   have s : State 80 120 2 := .inr (by decide)
   obtain ⟨w,hw,hv⟩ := cert_all s fit
   have b := drift_cost (a:=220) (b:=300) (c:=200) (d:=320) (by decide) q
   change 2*(cost 200 320 q - cost 220 300 q) = drift 80 120 q at b
   omega

theorem sixteen :
   let q : List Int := [220,80,80,220,80,80,80,220,80,140,220,80,140,220,80,80]
   q.length=16 ∧ Allowed 80 220 q ∧ cost 200 320 q - cost 220 300 q = 120 := by
   simp only [Allowed]
   refine ⟨by decide,?_,by decide⟩
   intro i hi
   simp at hi
   omega

/-
  Неравные суммы возникают, когда исходный план рассчитан по нижним
  границам, а новый по верхним. Разность сумм не зависит от общего хвоста.
-/
theorem affine_cost (a b c d : Int) (q : List Int) :
    2*(cost c d q - cost a b q) =
       (q.length:Int)*((c+d)-(a+b)) + drift (b-a) (d-c) q := by
   induction q generalizing a b c d with
   | nil => simp [cost,drift]
   | cons p q ih =>
     have h := ih (min (a+p) b) (max (a+p) b) (min (c+p) d) (max (c+p) d)
     have h1 : max (a+p) b-min (a+p) b = gap (b-a) p := by unfold gap; omega
     have h2 : max (c+p) d-min (c+p) d = gap (d-c) p := by unfold gap; omega
     have eq : (min (c+p) d + max (c+p) d)-(min (a+p) b+max (a+p) b) =
               (c+d)-(a+b) := by omega
     rw [h1,h2,eq] at h
     rw [cost,cost,drift,List.length_cons,Int.natCast_add,Int.natCast_one,
         Int.add_mul,Int.one_mul]
     omega

theorem affine_menu (a b c d : Int) (ms : List Menu) (gain : Int) :
    (ms.length:Int)*((c+d)-(a+b)) + worst (b-a) (d-c) ms ≤ 2*gain ↔
      ∀ q, Fits ms q → cost c d q - cost a b q ≤ gain := by
   have length : ∀ {qs : List Menu} {q : List Int}, Fits qs q → q.length=qs.length := by
     intro qs q h
     induction h with
     | nil => rfl
     | cons _ _ ih => simp [ih]
   constructor
   · intro t q fit
     have h := dp_bound (b-a) (d-c) fit
     have e := affine_cost a b c d q
     rw [length fit] at e
     omega
   · intro t
     obtain ⟨q,hq,h⟩ := dp_attained (b-a) (d-c) ms
     have e := affine_cost a b c d q
     rw [length hq] at e
     have k := t q hq
     omega

theorem guard_band {q : List Int} {L U a b c d k : Int}
    (l : 0 < L) (u : L ≤ U) (fit : Band L U q)
    (f : a ≤ b) (p : c ≤ d) (hk : 0 ≤ k)
    (check : code (b-a) (d-c) + ((q.length:Int)-1)*U ≤ k*(L+U)) :
    2*(cost c d q - cost a b q) ≤
      (q.length:Int)*((c+d)-(a+b)) + (2*k-q.length)*max (b-a-(d-c)) (d-c-(b-a)) := by
   rw [affine_cost]
   exact Int.add_le_add (Int.le_refl _) (count_band l u fit (by omega) (by omega) hk check)

end Bounded
